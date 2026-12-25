#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
// Append-only list guard (ORML-431). The skip-gate witness and allow-list files (tests/*-witness.txt, tests/*-allowlist.txt)
// are line lists that every branch appends to, so .gitattributes marks exactly them merge=union and a landing replay merges
// two appends without a conflict. A union merge keeps BOTH sides of a conflicting hunk and never complains, so a replay
// where one branch edited or removed an entry the other branch touched leaves a duplicate or a cut-off comment that no
// conflict marker shows. This guard is what makes that visible in the static stage, before the test stage reads the lists.
//   check       .gitattributes: the files under merge=union are exactly the tests/*-witness.txt and tests/*-allowlist.txt files
//               on disk (a part added later cannot miss the attribute, a file that is not a list cannot get it), each line
//               carries its one-line reason as the `#` line above it, and git itself resolves the attribute the same way (git
//               check-attr), with CHANGELOG.md, tests/engine-apis.txt, tests/Unit/Neemle.OrmLite.Tests.Unit/Ports/core-coupling-allowlist.txt and
//               tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/INDEX.md out of union; every one of those lists ends with a newline, has no CR, has no
//               entry key twice (the text before the first TAB, as scripts/SkipGate.cs reads it) and keeps each `#` comment
//               block directly above an entry (the header block at the top of the file is the one exception)
//   self-test   the same rules on planted lists and planted .gitattributes, one refused case per rule, and the rules over
//               mutants of the real lists and of the real .gitattributes (a duplicated entry, a cut-off comment block, a
//               dropped union line, a union line on the CHANGELOG), so that a rule that stopped looking would fail here
//   dotnet run scripts/AppendOnlyLists.cs -- self-test | check       exit 0 pass, 1 failure, 2 usage
// scripts/StageShape.cs requires the two steps of the ci.yml static stage (1 static) that run this script.
using System.Diagnostics;
using System.Text.RegularExpressions;

string[] OutOfUnion =
[
    "CHANGELOG.md",
    "tests/engine-apis.txt",
    "tests/Unit/Neemle.OrmLite.Tests.Unit/Ports/core-coupling-allowlist.txt",
    "tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/INDEX.md",
];

if (args.Length == 1 && args[0] == "self-test") return SelfTest();
if (args.Length == 1 && args[0] == "check") return Check();
Console.Error.WriteLine("usage: AppendOnlyLists.cs self-test | check");
return 2;

string Root()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
    throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
}

// the lists a union merge applies to: the witness and allow-list files directly under tests/
string[] ListsOnDisk(string root) =>
    Directory.EnumerateFiles(Path.Combine(root, "tests"), "*.txt", SearchOption.TopDirectoryOnly)
        .Select(f => "tests/" + Path.GetFileName(f))
        .Where(f => f.EndsWith("-witness.txt", StringComparison.Ordinal) || f.EndsWith("-allowlist.txt", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal).ToArray();

// ---- the lists ----

// the problems of one list, each naming its line; an empty list of problems is a pass
List<string> ListProblems(string text)
{
    var problems = new List<string>();
    if (text.Contains('\r')) problems.Add("carries a carriage return (CRLF)");
    if (text.Length > 0 && !text.EndsWith('\n'))
        problems.Add("does not end with a newline (a union merge would join its last line to the first line of the other side)");
    var lines = text.Split('\n');
    if (lines[^1].Length == 0) lines = lines[..^1];
    var firstEntry = Array.FindIndex(lines, IsEntry);
    var keys = new Dictionary<string, int>(StringComparer.Ordinal);
    for (var i = 0; i < lines.Length; i++)
    {
        if (IsEntry(lines[i]))
        {
            var key = lines[i].Contains('\t') ? lines[i][..lines[i].IndexOf('\t')] : lines[i];
            if (keys.TryGetValue(key, out var first)) problems.Add($"line {i + 1} repeats the entry of line {first}: {Clip(key)}");
            else keys[key] = i + 1;
            continue;
        }
        if (!IsComment(lines[i]) || (i > 0 && IsComment(lines[i - 1]))) continue;
        // the first line of a comment block: it must lead the file (the header) or sit directly above an entry
        var end = i;
        while (end + 1 < lines.Length && IsComment(lines[end + 1])) end++;
        var header = firstEntry < 0 || i < firstEntry;
        if (!header && (end + 1 >= lines.Length || !IsEntry(lines[end + 1])))
            problems.Add($"the comment block of lines {i + 1}-{end + 1} is not directly above an entry"
                + (end + 1 >= lines.Length ? " (the file ends there)" : " (a blank line follows)"));
    }
    return problems;
}

bool IsComment(string line) => line.StartsWith('#');

bool IsEntry(string line) => line.Length > 0 && line[0] != '#' && line.Trim().Length > 0;

string Clip(string text) => text.Length > 80 ? text[..80] + "..." : text;

// ---- .gitattributes ----

// the paths under merge=union, with a note for each that does not hold; `onDisk` are the lists that must be there
(List<string> Union, List<string> Problems) JudgeAttributes(string text, string[] onDisk)
{
    var problems = new List<string>();
    var union = new List<string>();
    var lines = text.Replace("\r", "").Split('\n');
    for (var i = 0; i < lines.Length; i++)
    {
        var parts = lines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || lines[i].StartsWith('#') || !parts.Skip(1).Contains("merge=union")) continue;
        var path = parts[0];
        if (parts.Length != 2) problems.Add($".gitattributes line {i + 1}: `{path}` carries other attributes beside merge=union");
        if (path.IndexOfAny(['*', '?', '[', '!']) >= 0)
            problems.Add($".gitattributes line {i + 1}: `{path}` is a pattern; list each file by its exact path");
        if (i == 0 || !lines[i - 1].StartsWith("# ", StringComparison.Ordinal))
            problems.Add($".gitattributes line {i + 1}: `{path}` has no one-line `# reason` directly above it");
        if (union.Contains(path)) problems.Add($".gitattributes line {i + 1}: `{path}` is listed twice");
        union.Add(path);
    }
    foreach (var path in union.Where(p => OutOfUnion.Contains(p, StringComparer.Ordinal)))
        problems.Add($"{path} must stay out of merge=union (it is edited in place, ordered or generated, not appended)");
    foreach (var path in union.Where(p => !onDisk.Contains(p, StringComparer.Ordinal) && !OutOfUnion.Contains(p, StringComparer.Ordinal)))
        problems.Add($"{path} is under merge=union but is not a tests/*-witness.txt or tests/*-allowlist.txt file on disk");
    foreach (var path in onDisk.Where(p => !union.Contains(p, StringComparer.Ordinal)))
        problems.Add($"{path} is an append-only list but .gitattributes does not put it under merge=union");
    return (union, problems);
}

// ---- check ----

int Check()
{
    var root = Root();
    var failures = new List<string>();
    var onDisk = ListsOnDisk(root);
    if (onDisk.Length == 0) failures.Add("no tests/*-witness.txt or tests/*-allowlist.txt file found");
    var attributes = Path.Combine(root, ".gitattributes");
    var (union, problems) = JudgeAttributes(File.Exists(attributes) ? File.ReadAllText(attributes) : "", onDisk);
    failures.AddRange(problems);
    foreach (var path in union.Concat(OutOfUnion).Concat(onDisk).Distinct())
        if (File.Exists(Path.Combine(root, path)) && ResolvedMerge(root, path) is var merge && (merge == "union") != union.Contains(path))
            failures.Add($"git resolves the merge attribute of {path} as `{merge}`, which differs from .gitattributes (is there a nested .gitattributes?)");
    foreach (var path in onDisk)
        foreach (var problem in ListProblems(File.ReadAllText(Path.Combine(root, path))))
            failures.Add(path + ": " + problem);
    foreach (var f in failures) Console.Error.WriteLine("FAIL: " + f);
    if (failures.Count == 0)
        Console.WriteLine($"PASS: {onDisk.Length} append-only lists are under merge=union, none repeats an entry or loses a comment pairing, and {OutOfUnion.Length} files stay out.");
    return failures.Count == 0 ? 0 : 1;
}

// git's own answer for the attribute: `union`, `unspecified`, ...
string ResolvedMerge(string root, string path)
{
    var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root };
    foreach (var a in new[] { "check-attr", "merge", "--", path }) info.ArgumentList.Add(a);
    using var p = Process.Start(info)!;
    var err = p.StandardError.ReadToEndAsync();
    var output = p.StandardOutput.ReadToEnd();
    p.WaitForExit();
    var match = Regex.Match(output, @": merge: (\S+)\s*$");
    return p.ExitCode == 0 && match.Success ? match.Groups[1].Value : "unknown (" + (output + err.Result).Trim() + ")";
}

// ---- self-test ----

int SelfTest()
{
    var failures = new List<string>();
    // lists: one passing shape and one refused case per rule
    const string Header = "# header of the list\n# second header line\n";
    ExpectList("a list with a header and entries", Header + "A.B\treason\nC.D\treason\n", null);
    ExpectList("a comment above an entry", Header + "# why E.F\nE.F\treason\n", null);
    ExpectList("a header-only list (an empty list)", Header, null);
    ExpectList("a blank line between entries", Header + "A.B\treason\n\nC.D\treason\n", null);
    ExpectList("a header followed by a blank line", Header + "\nA.B\treason\n", null);
    ExpectList("a repeated key", Header + "A.B\tfirst\nC.D\tx\nA.B\tsecond\n", "line 5 repeats the entry of line 3");
    ExpectList("a repeated whole line", Header + "A.B\treason\nA.B\treason\n", "line 4 repeats the entry of line 3");
    ExpectList("a repeated entry without a reason", Header + "A.B\nA.B\n", "repeats the entry");
    ExpectList("a comment block at the end of the file", Header + "A.B\treason\n# owed\n# by nobody\n", "lines 4-5 is not directly above an entry (the file ends there)");
    ExpectList("a comment block above a blank line", Header + "A.B\treason\n# why\n\nC.D\treason\n", "lines 4-4 is not directly above an entry (a blank line follows)");
    ExpectList("no newline at the end", Header + "A.B\treason", "does not end with a newline");
    ExpectList("a carriage return", Header + "A.B\treason\r\n", "carriage return");
    // a union merge as git does it: both sides of a conflicting hunk, one after the other
    ExpectList("two appends, as a union merge leaves them", Header + "A.B\tx\n# ours\nE.O\tours\n# theirs\nE.T\ttheirs\n", null);
    ExpectList("the same entry appended by both sides", Header + "A.B\tx\n# ours\nE.O\tours\n# theirs\nE.O\ttheirs\n", "repeats the entry of line 5");
    ExpectList("an entry kept by one side and removed by the other, comment kept", Header + "A.B\tx\n# why E.O\n", "is not directly above an entry");

    // .gitattributes: one passing text and one refused case per rule
    string[] disk = ["tests/a-witness.txt", "tests/a-allowlist.txt"];
    const string Good = "tests/Corpus/INDEX.md -text\n# the witness classes of a\ntests/a-witness.txt merge=union\n# the skips of a\ntests/a-allowlist.txt merge=union\n";
    ExpectAttributes("both lists under union, with reasons", Good, disk, null);
    ExpectAttributes("a list without the attribute", "# r\ntests/a-witness.txt merge=union\n", disk, "tests/a-allowlist.txt is an append-only list but .gitattributes does not put it under merge=union");
    ExpectAttributes("the CHANGELOG under union", Good + "# r\nCHANGELOG.md merge=union\n", disk, "CHANGELOG.md must stay out of merge=union");
    ExpectAttributes("the core-coupling ratchet under union", Good + "# r\ntests/Unit/Neemle.OrmLite.Tests.Unit/Ports/core-coupling-allowlist.txt merge=union\n", disk, "must stay out of merge=union");
    ExpectAttributes("the generated corpus index under union", Good + "# r\ntests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/INDEX.md merge=union\n", disk, "tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/INDEX.md must stay out of merge=union");
    ExpectAttributes("a file that is no list", Good + "# r\ntests/other.txt merge=union\n", disk, "tests/other.txt is under merge=union but is not a tests/*-witness.txt");
    ExpectAttributes("a pattern", "# r\ntests/*-witness.txt merge=union\n# r\ntests/a-allowlist.txt merge=union\n", disk, "is a pattern; list each file by its exact path");
    ExpectAttributes("a union line without a reason", "tests/a-witness.txt merge=union\n# r\ntests/a-allowlist.txt merge=union\n", disk, "has no one-line `# reason` directly above it");
    ExpectAttributes("a file listed twice", Good + "# r\ntests/a-witness.txt merge=union\n", disk, "`tests/a-witness.txt` is listed twice");
    ExpectAttributes("another attribute beside the union", "# r\ntests/a-witness.txt merge=union -text\n# r\ntests/a-allowlist.txt merge=union\n", disk, "carries other attributes beside merge=union");
    ExpectAttributes("a union written as a different attribute", "# r\ntests/a-witness.txt merge=ours\n# r\ntests/a-allowlist.txt merge=union\n", disk, "tests/a-witness.txt is an append-only list but");

    // the real files, mutated in memory: a rule that stopped looking would pass one of these
    var root = Root();
    var real = ListsOnDisk(root);
    if (real.Length == 0) failures.Add("the real lists were not found");
    foreach (var path in real)
    {
        var text = File.ReadAllText(Path.Combine(root, path));
        var good = ListProblems(text);
        if (good.Count > 0) failures.Add("the real " + path + " already fails: " + good[0]);
        var entries = text.Split('\n').Where(IsEntry).ToArray();
        if (entries.Length == 0) continue;
        var withDuplicate = text + entries[^1] + "\n";
        if (!ListProblems(withDuplicate).Any(p => p.Contains("repeats the entry", StringComparison.Ordinal)))
            failures.Add("the real " + path + " with its last entry repeated passes");
        if (!ListProblems(text + "# owed to nobody\n").Any(p => p.Contains("not directly above an entry", StringComparison.Ordinal)))
            failures.Add("the real " + path + " with a comment block at its end passes");
        if (!ListProblems(text.TrimEnd('\n')).Any(p => p.Contains("does not end with a newline", StringComparison.Ordinal)))
            failures.Add("the real " + path + " without its final newline passes");
    }
    var attributesText = File.ReadAllText(Path.Combine(root, ".gitattributes"));
    var (_, realProblems) = JudgeAttributes(attributesText, real);
    if (realProblems.Count > 0) failures.Add("the real .gitattributes already fails: " + realProblems[0]);
    var unionLines = attributesText.Split('\n').Where(l => l.EndsWith(" merge=union", StringComparison.Ordinal)).ToArray();
    if (unionLines.Length != real.Length) failures.Add($"the real .gitattributes has {unionLines.Length} union lines for {real.Length} lists");
    foreach (var line in unionLines)
        if (JudgeAttributes(attributesText.Replace(line + "\n", ""), real).Problems.Count == 0)
            failures.Add("the real .gitattributes without `" + line + "` passes");
    if (JudgeAttributes(attributesText + "# r\nCHANGELOG.md merge=union\n", real).Problems.Count == 0)
        failures.Add("the real .gitattributes with the CHANGELOG under union passes");

    foreach (var f in failures) Console.Error.WriteLine("SELF-TEST FAIL: " + f);
    Console.WriteLine("self-test: " + (failures.Count == 0 ? "all cases hold" : failures.Count + " failed"));
    return failures.Count == 0 ? 0 : 1;

    void ExpectList(string name, string text, string? expected)
    {
        var found = ListProblems(text);
        var ok = expected is null ? found.Count == 0 : found.Any(p => p.Contains(expected, StringComparison.Ordinal));
        if (!ok) failures.Add($"{name}: expected {(expected is null ? "no problem" : "`" + expected + "`")}, got [{string.Join("; ", found)}]");
    }

    void ExpectAttributes(string name, string text, string[] onDisk, string? expected)
    {
        var found = JudgeAttributes(text, onDisk).Problems;
        var ok = expected is null ? found.Count == 0 : found.Any(p => p.Contains(expected, StringComparison.Ordinal));
        if (!ok) failures.Add($"{name}: expected {(expected is null ? "no problem" : "`" + expected + "`")}, got [{string.Join("; ", found)}]");
    }
}
