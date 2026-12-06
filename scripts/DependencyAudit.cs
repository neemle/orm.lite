#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
// Dependency audit gate (ORML-414). Directory.Build.props lists NU1901-NU1904 in WarningsNotAsErrors on purpose (a
// local or offline build must not go red on an advisory), so `dotnet build -warnaserror` can never fail on a vulnerable
// package; this script is the gate that does. It runs in the ci.yml job `1 static`, after the strict Release build (the
// restore assets exist by then). Decision record: ORML-414 (the mechanism and threshold are the tech lead's, the
// standing policy that a new advisory may red every build, pull request and tag is the owner's open question OQ-1).
//   check [<slnx|csproj>]   exit 1 when any of the following holds, 0 when none does:
//     1. `dotnet list <slnx> package --vulnerable --include-transitive --format json --no-restore` (it exits 0 on a
//        finding, so its JSON is parsed here) names a High or Critical package, direct or transitive, in any project;
//     2. the restore of any project logged NU1903 or NU1904 (project.assets.json `logs`). Why a second channel: on the
//        SDK 10.0.100 `dotnet list package --vulnerable` did not report log4net 2.0.8 (critical, GHSA-2cwj-8chv-9pp9)
//        although the restore of the same project logged NU1904 for it (the SDK 11.0.100 does report it); the two
//        channels are unioned, never traded. The assets file is read only in the versions whose `logs` were captured
//        from a real restore, 3 (SDK 10.0.100) and 4 (SDK 11.0.100, the SDK of the ubuntu-latest runner);
//     3. the audit data is not there: empty or unparseable output, an unknown JSON `version`, a non-empty `problems`
//        list, no sources, a solution project missing from the output, a non-zero exit, a project that was not
//        restored (no obj/project.assets.json), an assets file of another version, or a restore that logged NU1900
//        (audit source unreachable). Only the
//        unreachable-data class is retried (3 attempts, 5 s and 15 s apart); a finding is never retried;
//     4. a file of the repository sets NuGetAudit=false (or NuGetAuditMode=direct) outside the closed exempt list
//        below, or a listed file no longer does. The scan covers *.csproj, *.props, *.targets, *.template, *.cs, *.yml
//        and *.yaml (and *.rsp, the MSBuild auto-response files) everywhere but bin, obj, artifacts, .git,
//        node_modules, TestResults, .tools and this script, so a NuGetAudit=false in a shared props or targets file, or
//        in the text a run-time generated consumer is written from, is seen too; a line that starts with // or # is a
//        comment and is not read.
//   self-test               no network, no solution restore; every assertion has a negative case
// A clean `dotnet list --vulnerable` run lists every project with its path only (no `frameworks`), so a project without
// `frameworks` is clean; a run that read nothing is told apart by the checks of item 3, not by that shape.
// Not covered, and said so in docs/development.md: demo/, examples/ and artifacts/ (not in the solution, not shipped,
// no NuGetAudit=false in them), and the ILCompiler and runtime packs that a NativeAOT publish downloads. Moderate and
// Low advisories stay warnings. `dotnet list package --vulnerable` ignores NuGetAuditSuppress, NuGetAuditLevel, a
// NoWarn of NU1903/NU1904 and NuGetAudit=false (checked on the SDK 10.0.100, docs/development.md), so those narrow the
// restore-log channel only; this item builds no suppression (OQ-2).
// The fixtures of scripts/fixtures/dependency-audit are captures of real runs (SDK 10.0.100, nuget.org vulnerability
// data of 2026-12-06): the `dotnet list package --vulnerable --include-transitive --format json --no-restore` output of
// this solution and of scratch projects outside the repository (Newtonsoft.Json 12.0.1; Microsoft.Rest.ClientRuntime
// 2.3.0 with its transitive Newtonsoft.Json 8.0.3; a mix of log4net, SharpZipLib, Npgsql and others), of a refused
// source and of an unreachable one, and the project.assets.json of a clean and of a log4net 2.0.8 project. The
// fixtures named -sdk11 are captures of the SDK 11.0.100 (the mcr.microsoft.com/dotnet/sdk:11.0 image, the SDK that the
// CI runner uses) and are byte for byte as written; in the others the only edit is the checkout path, replaced by
// /work/repo, /work/scratch and /home/user. Only the fail-closed shapes of the self-test are written by hand.
//   dotnet run scripts/DependencyAudit.cs -- check [<slnx|csproj>] | self-test      exit 0 pass, 1 failure, 2 usage
// scripts/StageShape.cs requires the self-test step before and the check step after the build of the `1 static` job.
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

// The closed list of files that may set NuGetAudit=false, each with the reason it is exempt. The four AOT projects are
// outside the solution (their publish needs the linux-x64 ILCompiler packs), are CI-only consumers that are never
// shipped, and take no package of their own beyond project references to src/ and Neemle.CSharpComposer or
// Neemle.JsonLite, which the solution audits. The other three are the text of the throwaway consumers that the pack
// check and the integration tier write at run time.
(string Path, string Reason)[] Exempt =
[
    ("tests/AotSmoke/AotSmoke.csproj", "NativeAOT smoke consumer, not in the solution, never shipped"),
    ("tests/ForeignKeysAot/ForeignKeysAot.csproj", "NativeAOT smoke consumer, not in the solution, never shipped"),
    ("tests/SchemaDiffAot/SchemaDiffAot.csproj", "NativeAOT smoke consumer, not in the solution, never shipped"),
    ("tests/StreamingAot/StreamingAot.csproj", "NativeAOT smoke consumer, not in the solution, never shipped"),
    ("tests/PackConsumer/Consumer.csproj.template", "throwaway pack consumer generated at run time, never shipped"),
    ("tests/Integration/Neemle.OrmLite.Tests.Integration/ConsumerBuild/ConsumerBuild.cs",
        "throwaway consumer project text written at run time, never shipped"),
    ("scripts/PackCheck.cs", "throwaway consumer projects the pack check writes at run time, never shipped"),
];
const string Self = "scripts/DependencyAudit.cs";
string[] FailingSeverities = ["High", "Critical"];
string[] WarningSeverities = ["Low", "Moderate"];
string[] ScannedExtensions = [".csproj", ".props", ".targets", ".template", ".rsp", ".cs", ".yml", ".yaml"];
string[] SkippedFolders = ["bin", "obj", "artifacts", ".git", "node_modules", "TestResults", ".tools"];
int[] BackoffSeconds = [5, 15];
// the versions of project.assets.json whose `logs` shape was captured from a real restore: 3 (SDK 10.0.100) and 4
// (SDK 11.0.100, the SDK of the ubuntu-latest runner); any other version fails closed until it is captured
int[] AssetsVersions = [3, 4];
const int Attempts = 3;
var AuditOff = new Regex(@"NuGetAudit\s*(>|=|:)\s*\\?['""]?false|<NuGetAudit\b[^>]*>\s*['""]?false"
    + @"|NuGetAuditMode\s*(>|=|:)\s*\\?['""]?direct", RegexOptions.IgnoreCase);

if (args.Length == 1 && args[0] == "self-test") return SelfTest();
if (args.Length is 1 or 2 && args[0] == "check") return Check(args.Length == 2 ? args[1] : null);
Console.Error.WriteLine("usage: DependencyAudit.cs check [<slnx|csproj>] | self-test");
return 2;

// ---- the pure seams ----

// the verdict of one reading of the list output: what failed, and what class of failure it is (Unavailable is the one
// that is retried)
Verdict Judge(string text, int exit, string[] expectedProjects)
{
    if (string.IsNullOrWhiteSpace(text)) return new(Kind.Unavailable, ["the list output is empty"]);
    JsonDocument doc;
    try { doc = JsonDocument.Parse(text); }
    catch (JsonException) { return new(Kind.Unavailable, ["the list output is not JSON: " + Head(text)]); }
    using (doc)
    {
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return new(Kind.Invalid, ["the list output is not a JSON object"]);
        if (!root.TryGetProperty("version", out var v) || !v.TryGetInt32(out var version) || version != 1)
            return new(Kind.Invalid, ["the list output has an unknown `version` (this script reads version 1)"]);
        var found = new List<string>();
        var warned = new List<string>();
        var bad = new List<string>();
        Projects(root, expectedProjects, found, warned, bad);
        if (bad.Count > 0)
            return new(Kind.Invalid, [.. bad, .. found.Select(m => "and a vulnerable package: " + m)], warned);
        if (found.Count > 0) return new(Kind.Finding, found, warned);
        var problems = Problems(root);
        if (problems.Count > 0) return new(Kind.Unavailable, problems, warned);
        if (exit != 0) return new(Kind.Unavailable, ["dotnet list package exited with " + exit], warned);
        return new(Kind.Pass, [], warned);
    }
}

string Head(string text) => "`" + (text.Length > 200 ? text[..200] + "..." : text).Replace("\n", " | ") + "`";

List<string> Problems(JsonElement root)
{
    var list = new List<string>();
    if (!root.TryGetProperty("problems", out var problems)) return list;
    if (problems.ValueKind != JsonValueKind.Array) return ["`problems` is not an array"];
    foreach (var p in problems.EnumerateArray())
        list.Add("problem: " + Str(p, "level") + " " + Str(p, "text") + " (" + Str(p, "project") + ")");
    return list;
}

string Str(JsonElement e, string name) =>
    e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        ? v.GetString()! : "";

void Projects(JsonElement root, string[] expected, List<string> found, List<string> warned, List<string> bad)
{
    if (!root.TryGetProperty("sources", out var sources) || sources.ValueKind != JsonValueKind.Array
        || sources.GetArrayLength() == 0) bad.Add("the list output names no source, so no vulnerability data was read");
    if (!root.TryGetProperty("projects", out var projects) || projects.ValueKind != JsonValueKind.Array)
    {
        bad.Add("the list output has no `projects` array");
        return;
    }
    var paths = projects.EnumerateArray().Select(p => Str(p, "path").Replace('\\', '/')).ToList();
    foreach (var e in expected.Where(e => !paths.Any(p => p == e || p.EndsWith("/" + e, StringComparison.Ordinal))))
        bad.Add("the project " + e + " is missing from the list output");
    foreach (var project in projects.EnumerateArray())
    {
        if (!project.TryGetProperty("frameworks", out var frameworks)) continue;
        if (frameworks.ValueKind != JsonValueKind.Array)
            bad.Add(Str(project, "path") + ": `frameworks` is not an array");
        else foreach (var f in frameworks.EnumerateArray()) Framework(Str(project, "path"), f, found, warned, bad);
    }
}

void Framework(string project, JsonElement f, List<string> found, List<string> warned, List<string> bad)
{
    var name = project + " [" + Str(f, "framework") + "]";
    var sections = new[] { "topLevelPackages", "transitivePackages" }.Where(s => f.TryGetProperty(s, out _)).ToList();
    if (sections.Count == 0) bad.Add(name + " lists no package section although the project has a framework entry");
    foreach (var section in sections)
    {
        var packages = f.GetProperty(section);
        if (packages.ValueKind != JsonValueKind.Array) bad.Add(name + ": `" + section + "` is not an array");
        else foreach (var p in packages.EnumerateArray())
            Package(name, section == "transitivePackages" ? "transitive" : "top-level", p, found, warned, bad);
    }
}

void Package(string where, string kind, JsonElement p, List<string> found, List<string> warned, List<string> bad)
{
    var id = Str(p, "id");
    var label = where + " " + id + " " + Str(p, "resolvedVersion") + " (" + kind + ")";
    if (id.Length == 0 || !p.TryGetProperty("vulnerabilities", out var vulns) || vulns.ValueKind != JsonValueKind.Array
        || vulns.GetArrayLength() == 0)
    {
        bad.Add(where + ": a package of `--vulnerable` output with no id or no vulnerabilities: " + label);
        return;
    }
    foreach (var vuln in vulns.EnumerateArray())
    {
        var severity = Str(vuln, "severity");
        var line = label + " " + severity + " " + Str(vuln, "advisoryurl");
        if (FailingSeverities.Contains(severity, StringComparer.OrdinalIgnoreCase)) found.Add(line);
        else if (WarningSeverities.Contains(severity, StringComparer.OrdinalIgnoreCase)) warned.Add(line);
        else bad.Add("severity `" + severity + "` is not Low, Moderate, High or Critical: " + line);
    }
}

// the restore-time channel: the `logs` of one project.assets.json; returns the failures (empty = clean)
List<string> JudgeAssets(string label, string text)
{
    var fails = new List<string>();
    JsonDocument doc;
    try { doc = JsonDocument.Parse(text); }
    catch (JsonException) { return [label + ": project.assets.json is not JSON"]; }
    using (doc)
    {
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var v)
            || !v.TryGetInt32(out var version) || !AssetsVersions.Contains(version)
            || !root.TryGetProperty("project", out _))
            return [label + ": project.assets.json is not an assets file of a verified version "
                + "(3 from the SDK 10.0.100, 4 from the SDK 11.0.100; an unknown one fails closed)"];
        if (!root.TryGetProperty("logs", out var logs)) return fails;
        foreach (var log in logs.EnumerateArray())
        {
            var code = Str(log, "code");
            if (code is "NU1903" or "NU1904")
                fails.Add($"{label}: restore logged {code} {Str(log, "libraryId")}: {Str(log, "message")}");
            else if (code == "NU1900")
                fails.Add(label + ": no audit data, the restore logged NU1900, the audit source was unreachable "
                    + "(not retried, rerun the job): " + Str(log, "message"));
        }
    }
    return fails;
}

// the files that set NuGetAudit=false, from (relative path, text) pairs
SortedSet<string> Setters(IEnumerable<(string Path, string Text)> files) =>
    new(files.Where(f => f.Path != Self && AuditOff.IsMatch(Uncommented(f.Text))).Select(f => f.Path),
        StringComparer.Ordinal);

// the text without its whole-line comments (a line that starts with // or #): a mention of the setting in a comment is
// not a setting; a comment after code on the same line is still read, so it cannot hide a setter
string Uncommented(string text) => string.Join('\n', text.Split('\n').Where(l =>
    !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && !l.TrimStart().StartsWith('#')));

List<string> JudgeExempt(SortedSet<string> setters, string[] listed)
{
    var f = new List<string>();
    foreach (var s in setters.Where(s => !listed.Contains(s)))
        f.Add(s + " sets NuGetAudit=false (or NuGetAuditMode=direct) and is not in the exempt list of "
            + "scripts/DependencyAudit.cs (remove the setting, or list the file there with the reason it is exempt)");
    foreach (var l in listed.Where(l => !setters.Contains(l)))
        f.Add(l + " is in the exempt list but no longer sets NuGetAudit=false "
            + "(or is gone): remove the entry, an exemption must not rot");
    return f;
}

// runs `attempt` until it is not Unavailable, at most `Attempts` times; a finding or an invalid output is final
Verdict Retry(Func<int, Verdict> attempt, Action<int> sleep, out int tries)
{
    var verdict = attempt(1);
    tries = 1;
    while (verdict.Kind == Kind.Unavailable && tries < Attempts)
    {
        Console.Error.WriteLine("dependency audit: attempt " + tries + " found no audit data ("
            + string.Join("; ", verdict.Messages) + "), retrying");
        sleep(BackoffSeconds[tries - 1]);
        verdict = attempt(++tries);
    }
    return verdict;
}

// ---- the file and process seams ----

string Root()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
    throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
}

IEnumerable<(string Path, string Text)> ReadScanned(string root)
{
    var pending = new Stack<string>([root]);
    while (pending.Count > 0)
    {
        var dir = pending.Pop();
        foreach (var d in Directory.EnumerateDirectories(dir).Where(d => !SkippedFolders.Contains(Path.GetFileName(d))))
            pending.Push(d);
        foreach (var f in Directory.EnumerateFiles(dir).Where(f => ScannedExtensions.Contains(Path.GetExtension(f))))
            yield return (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f));
    }
}

// the projects of a solution as repository-relative paths, read from the .slnx itself (no second list); a project
// file given instead is its own list
string[] ProjectsOf(string root, string target)
{
    if (target.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        return [Path.GetFullPath(target).Replace('\\', '/')];
    var slnx = System.Xml.Linq.XDocument.Load(target);
    var paths = slnx.Descendants("Project").Select(p => (string?)p.Attribute("Path")).OfType<string>().ToArray();
    if (paths.Length == 0) throw new InvalidOperationException(target + " lists no project");
    return paths.Select(p => p.Replace('\\', '/')).ToArray();
}

(string Output, int Exit) RunList(string target)
{
    var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var a in new[] { "list", target, "package", "--vulnerable", "--include-transitive", "--format", "json",
        "--no-restore" }) info.ArgumentList.Add(a);
    using var p = Process.Start(info)!;
    var err = p.StandardError.ReadToEndAsync();
    var output = p.StandardOutput.ReadToEndAsync();
    if (!Task.WhenAll(output, err).Wait(TimeSpan.FromMinutes(2)))
    {
        p.Kill(true);
        return ("", -1);
    }
    p.WaitForExit();
    return (output.Result + (output.Result.TrimStart().StartsWith('{') ? "" : err.Result), p.ExitCode);
}

Verdict ReadList(string target, string[] projects)
{
    var r = RunList(target);
    return Judge(r.Output, r.Exit, projects);
}

int Check(string? target)
{
    var root = Root();
    target ??= Path.Combine(root, "Neemle.OrmLite.slnx");
    if (!File.Exists(target))
    {
        Console.Error.WriteLine("FAIL: " + target + " does not exist");
        return 1;
    }
    var projects = ProjectsOf(root, target);
    var fails = JudgeExempt(Setters(ReadScanned(root)), Exempt.Select(e => e.Path).ToArray());
    var verdict = Retry(_ => ReadList(target, projects), Sleep, out var tries);
    foreach (var w in verdict.Warnings) Console.WriteLine("WARN (below the failing severities): " + w);
    fails.AddRange(verdict.Messages.Select(m => verdict.Kind switch
    {
        Kind.Finding => "vulnerable package: " + m,
        Kind.Unavailable => "no audit data after " + tries + " attempt(s): " + m,
        Kind.Invalid => "unusable audit output: " + m,
        _ => m,
    }));
    foreach (var p in projects.Select(p => Path.IsPathRooted(p) ? p : Path.Combine(root, p)))
    {
        var assets = Path.Combine(Path.GetDirectoryName(p)!, "obj", "project.assets.json");
        if (!File.Exists(assets)) fails.Add(p + ": not restored (no obj/project.assets.json)");
        else fails.AddRange(JudgeAssets(Label(root, p), File.ReadAllText(assets)));
    }
    foreach (var f in fails) Console.Error.WriteLine("FAIL: " + f);
    if (fails.Count == 0)
        Console.WriteLine("PASS: no High or Critical package in " + projects.Length + " project(s), "
            + Exempt.Length + " exempt file(s) as listed.");
    else Console.Error.WriteLine("dependency audit failed (docs/development.md, Dependency audit): a vulnerable "
        + "package is fixed by a bump or a replacement, an outage of the vulnerability source by a rerun.");
    return fails.Count == 0 ? 0 : 1;
}

string Label(string root, string project)
{
    var relative = Path.GetRelativePath(root, project);
    return relative.StartsWith("..", StringComparison.Ordinal) ? project : relative;
}

void Sleep(int seconds) => Thread.Sleep(TimeSpan.FromSeconds(seconds));

// ---- self-test ----

string Fixture(string name)
{
    var path = Path.Combine(Root(), "scripts", "fixtures", "dependency-audit", name);
    return File.Exists(path) ? File.ReadAllText(path) : throw new FileNotFoundException(path);
}

int SelfTest()
{
    var failed = 0;
    void Expect(string name, bool ok, string detail = "")
    {
        if (ok) return;
        failed++;
        Console.Error.WriteLine("SELF-TEST FAIL: " + name + (detail.Length > 0 ? ": " + detail : ""));
    }
    var cases = 0;
    void Judged(string name, string text, int exit, string[] projects, Kind kind, params string[] mentions)
    {
        cases++;
        var v = Judge(text, exit, projects);
        var all = string.Join(" | ", v.Messages);
        Expect(name, v.Kind == kind && mentions.All(m => all.Contains(m, StringComparison.Ordinal)),
            "expected " + kind + " with " + string.Join(", ", mentions) + ", got " + v.Kind + ": " + all);
    }
    var solution = new[] { "src/Core/Core.csproj", "src/Generator/Generator.csproj", "src/Postgres/Postgres.csproj",
        "src/Runtime/Runtime.csproj", "src/Sql/Sql.csproj", "src/Sqlite/Sqlite.csproj",
        "tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj",
        "tests/Ports.Tests/Ports.Tests.csproj", "tests/Tests/Tests.csproj",
        "tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj" };
    var clean = Fixture("list-clean.json");
    // real captures
    Judged("this solution, clean (real capture)", clean, 0, solution, Kind.Pass);
    Judged("this solution, clean (real capture, SDK 11.0.100)", Fixture("list-clean-sdk11.json"), 0, solution,
        Kind.Pass);
    Judged("log4net 2.0.8 Critical as the SDK 11.0.100 reports it", Fixture("list-critical-sdk11.json"), 0,
        ["L4n.csproj"], Kind.Finding, "log4net 2.0.8 (top-level) Critical", "GHSA-2cwj-8chv-9pp9");
    Judged("log4net 2.0.8 as the SDK 10.0.100 reports it: nothing, the blind shape the assets channel exists for",
        Fixture("list-blind-sdk10.json"), 0, ["L.csproj"], Kind.Pass);
    Judged("a High top-level package names package, version, severity and advisory", Fixture("list-high-toplevel.json"),
        0, ["Vuln.csproj"], Kind.Finding, "Newtonsoft.Json", "12.0.1", "High", "GHSA-5crp-9r3c-p9vr", "top-level");
    Judged("a High transitive package is found under a Moderate top-level one", Fixture("list-high-transitive.json"),
        0, ["Trans.csproj"], Kind.Finding, "Newtonsoft.Json 8.0.3 (transitive) High");
    Judged("a Moderate-only run passes", Fixture("list-moderate-only.json"), 0, ["Crit.csproj"], Kind.Pass);
    var mixed = Judge(Fixture("list-critical-mixed.json"), 0, ["Multi.csproj"]);
    Expect("a Critical transitive package is found among Moderate and High ones", mixed.Kind == Kind.Finding
        && mixed.Messages.Any(m => m.Contains("System.Drawing.Common 4.7.0 (transitive) Critical"))
        && mixed.Messages.Any(m => m.Contains("Npgsql") && m.Contains("High") && m.Contains("top-level")));
    Expect("a Moderate package is a warning and not a finding", mixed.Warnings.Any(w => w.Contains("log4net"))
        && !mixed.Messages.Any(m => m.Contains("log4net")));
    cases += 2;
    Judged("a refused source is a problem, so no data", Fixture("list-problems.json"), 1, ["Vuln.csproj"],
        Kind.Unavailable, "NuGet requires HTTPS sources");
    Judged("the same output with exit 0 is still no data", Fixture("list-problems.json"), 0, ["Vuln.csproj"],
        Kind.Unavailable, "problem:");
    Judged("an unreachable source (plain text output)", Fixture("list-outage.txt"), 1, ["Vuln.csproj"],
        Kind.Unavailable, "not JSON", "Unable to load the service index");
    // the fail-closed shapes, written by hand
    Judged("empty output", "", 0, solution, Kind.Unavailable, "empty");
    Judged("blank output", " \n ", 0, solution, Kind.Unavailable, "empty");
    Judged("garbage output", "restore failed", 0, solution, Kind.Unavailable, "not JSON");
    Judged("a JSON array", "[]", 0, solution, Kind.Invalid, "not a JSON object");
    Judged("an empty object", "{}", 0, solution, Kind.Invalid, "unknown `version`");
    Judged("an unknown version", clean.Replace("\"version\": 1", "\"version\": 2"), 0, solution, Kind.Invalid,
        "unknown `version`");
    Judged("a fractional version", clean.Replace("\"version\": 1", "\"version\": 1.5"), 0, solution, Kind.Invalid,
        "unknown `version`");
    Judged("a clean output with a non-zero exit", clean, 1, solution, Kind.Unavailable, "exited with 1");
    Judged("a High finding with a non-zero exit is still a finding", Fixture("list-high-toplevel.json"), 1,
        ["Vuln.csproj"], Kind.Finding, "Newtonsoft.Json");
    Judged("a solution project missing from the output", clean, 0, [.. solution, "src/Missing/Missing.csproj"],
        Kind.Invalid, "src/Missing/Missing.csproj is missing");
    Judged("no sources", clean.Replace("\"sources\"", "\"sourcez\""), 0, solution, Kind.Invalid, "no source");
    Judged("an empty sources array", "{\"version\":1,\"sources\":[],\"projects\":[]}", 0, [], Kind.Invalid,
        "no source");
    Judged("no projects array", "{\"version\":1,\"sources\":[\"s\"]}", 0, solution, Kind.Invalid, "no `projects`");
    var emptyProblems = clean.Replace("\"projects\"", "\"problems\": [],\n  \"projects\"");
    Judged("an empty problems list is not a problem", emptyProblems, 0, solution, Kind.Pass);
    var high = Fixture("list-high-toplevel.json");
    Judged("severity is matched without case", high.Replace("\"High\"", "\"high\""), 0, ["Vuln.csproj"], Kind.Finding,
        "Newtonsoft.Json");
    Judged("Critical fails", high.Replace("\"High\"", "\"Critical\""), 0, ["Vuln.csproj"], Kind.Finding, "Critical");
    Judged("Moderate passes", high.Replace("\"High\"", "\"Moderate\""), 0, ["Vuln.csproj"], Kind.Pass);
    Judged("Low passes", high.Replace("\"High\"", "\"Low\""), 0, ["Vuln.csproj"], Kind.Pass);
    Judged("an unknown severity", high.Replace("\"High\"", "\"Severe\""), 0, ["Vuln.csproj"], Kind.Invalid, "Severe");
    Judged("a package without vulnerabilities", high.Replace("\"vulnerabilities\"", "\"vulnerabilitiez\""), 0,
        ["Vuln.csproj"], Kind.Invalid, "no id or no vulnerabilities");
    Judged("a framework without package sections", high.Replace("\"topLevelPackages\"", "\"packages\""), 0,
        ["Vuln.csproj"], Kind.Invalid, "lists no package section");
    Judged("packages in the transitive section only", Fixture("list-high-transitive.json")
        .Replace("\"topLevelPackages\"", "\"packages\""), 0, ["Trans.csproj"], Kind.Finding, "(transitive)");
    // the restore-time channel
    void Assets(string name, string text, bool pass, params string[] mentions)
    {
        cases++;
        var fails = JudgeAssets("P.csproj", text);
        Expect(name, (fails.Count == 0) == pass && mentions.All(m => string.Join(" | ", fails).Contains(m)),
            "got: " + string.Join(" | ", fails));
    }
    Assets("a clean assets file (real capture)", Fixture("assets-clean.json"), true);
    Assets("an assets file whose restore logged NU1904 (real capture; `dotnet list` did not report it)",
        Fixture("assets-critical.json"), false, "NU1904", "log4net", "critical");
    Assets("a clean assets file of version 4 (real capture, SDK 11.0.100)", Fixture("assets-clean-sdk11.json"), true);
    Assets("an assets file of version 4 whose restore logged NU1904 (real capture, SDK 11.0.100)",
        Fixture("assets-critical-sdk11.json"), false, "NU1904", "log4net", "critical");
    var v4 = Fixture("assets-critical-sdk11.json");
    Assets("an assets file of version 5 fails closed", v4.Replace("\"version\": 4", "\"version\": 5"), false,
        "verified version");
    Assets("an assets file of version 4.5 fails closed", v4.Replace("\"version\": 4", "\"version\": 4.5"), false,
        "verified version");
    Assets("an assets file of version 2 fails closed", v4.Replace("\"version\": 4", "\"version\": 2"), false,
        "verified version");
    Assets("a version 4 file without `project` fails closed", v4.Replace("\"project\"", "\"projectz\""), false,
        "verified version");
    Assets("NU1902 only passes", Fixture("assets-critical.json").Replace("NU1904", "NU1902"), true);
    Assets("NU1903 fails", Fixture("assets-critical.json").Replace("NU1904", "NU1903"), false, "NU1903");
    Assets("NU1900 fails", Fixture("assets-critical.json").Replace("NU1904", "NU1900"), false, "NU1900");
    Assets("an assets file that is not JSON", "x", false, "not JSON");
    var otherVersion = Fixture("assets-clean.json").Replace("\"version\": 3", "\"version\": 9");
    Assets("an assets file of version 9 fails closed", otherVersion, false, "verified version");
    // the NuGetAudit=false scan
    var exempt = Exempt.Select(e => e.Path).ToArray();
    var asListed = new SortedSet<string>(exempt, StringComparer.Ordinal);
    void Scan(string name, SortedSet<string> setters, bool pass, params string[] mentions)
    {
        cases++;
        var fails = JudgeExempt(setters, exempt);
        Expect(name, (fails.Count == 0) == pass && mentions.All(m => string.Join(" | ", fails).Contains(m)),
            "got: " + string.Join(" | ", fails));
    }
    Scan("the exempt list exactly", asListed, true);
    Scan("an unlisted csproj", [.. asListed, "src/Core/Core.csproj"], false,
        "src/Core/Core.csproj sets NuGetAudit=false");
    Scan("an unlisted shared props file", [.. asListed, "tests/Directory.Build.props"], false, "Directory.Build.props");
    Scan("an unlisted targets file", [.. asListed, "build/Audit.targets"], false, "build/Audit.targets");
    Scan("a listed file that stopped setting it", new(asListed.Skip(1), StringComparer.Ordinal), false,
        "no longer sets NuGetAudit=false");
    var forms = new[]
    {
        "<NuGetAudit>false</NuGetAudit>", "<NuGetAudit> False </NuGetAudit>",
        "<NuGetAudit Condition=\"x\">false</NuGetAudit>",
        "dotnet build -p:NuGetAudit=false", "dotnet build /p:NuGetAudit=false", "\"-p:NuGetAudit=false\"",
        "<NuGetAudit>\nfalse</NuGetAudit>", "NuGetAudit = false", "<NuGetAudit>\\\"false",
    };
    foreach (var form in forms)
    {
        cases++;
        Expect("the form is seen: " + form.Replace("\n", "\\n"), Setters([("x.cs", form)]).Count == 1);
    }
    var others = new[] { "<NuGetAudit>true</NuGetAudit>", "<NuGetAuditLevel>high</NuGetAuditLevel>", "NuGetAudit" };
    foreach (var form in others)
    {
        cases++;
        Expect("the form is not a setter: " + form, Setters([("x.cs", form)]).Count == 0);
    }
    cases++;
    Expect("the script itself is not scanned", Setters([(Self, forms[0])]).Count == 0);
    ScanTree(Expect, ref cases);
    // the retry: only the unavailable class, at most three attempts
    Func<Kind[], (Kind Last, int Tries, int Sleeps)> run = kinds =>
    {
        var sleeps = 0;
        var v = Retry(n => new Verdict(kinds[Math.Min(n, kinds.Length) - 1], ["x"]), _ => sleeps++, out var tries);
        return (v.Kind, tries, sleeps);
    };
    cases += 5;
    Expect("a finding is not retried", run([Kind.Finding, Kind.Pass]) == (Kind.Finding, 1, 0));
    Expect("an invalid output is not retried", run([Kind.Invalid, Kind.Pass]) == (Kind.Invalid, 1, 0));
    Expect("an outage that ends is retried", run([Kind.Unavailable, Kind.Pass]) == (Kind.Pass, 2, 1));
    Expect("an outage is retried three times, then fails", run([Kind.Unavailable]) == (Kind.Unavailable, 3, 2));
    Expect("a pass is not retried", run([Kind.Pass]) == (Kind.Pass, 1, 0));
    // reviewer test, placed unchanged (ORML-414, FULL, round 1)
    cases++;
    Expect("the YAML env spelling is seen",
        Setters([(".github/workflows/ci.yml", "NuGetAudit: 'false'")]).Count == 1);
    // reviewer test, placed unchanged (ORML-414, FULL, round 1)
    Judged("a real finding is still named when the output is also anomalous",
        Fixture("list-high-toplevel.json")
            .Replace("/work/scratch/vuln/Vuln.csproj", "/work/scratch/other/Other.csproj"),
        0, ["Vuln.csproj"], Kind.Invalid, "Newtonsoft.Json");
    // reviewer test, placed unchanged (ORML-414, FULL, round 1)
    cases++;
    Expect("NuGetAuditMode is a setter",
        Setters([("Directory.Build.props", "<NuGetAuditMode>direct</NuGetAuditMode>")]).Count == 1);
    // reviewer test, placed unchanged (ORML-414, FULL, round 2)
    // (one setup line added, Directory.CreateDirectory: as written the folder was never created)
    cases++;
    var rspRoot = Path.Combine(Path.GetTempPath(), "dependency-audit-rsp-" + Guid.NewGuid().ToString("N"));
    try
    {
        Directory.CreateDirectory(rspRoot);
        File.WriteAllText(Path.Combine(rspRoot, "Directory.Build.rsp"), "-p:NuGetAuditMode=direct\n");
        Expect("an MSBuild auto-response file that narrows the audit is seen",
            Setters(ReadScanned(rspRoot)).Count == 1,
            "seen: " + string.Join(",", Setters(ReadScanned(rspRoot))));
    }
    finally { Directory.Delete(rspRoot, true); }
    // reviewer test, placed unchanged (ORML-414, FULL, round 2)
    cases++;
    Expect("a comment that only names the setting is not a setter",
        Setters([("src/Core/AuditNote.cs", "// NuGetAudit=false is refused by the gate; do not add it")]).Count == 0);
    Console.WriteLine("self-test: " + cases + " cases, " + failed + " failed");
    return failed == 0 ? 0 : 1;
}

// the real file seam on a planted tree: the scan sees props, targets, template, .cs and workflow text, and skips bin,
// obj and artifacts
void ScanTree(Action<string, bool, string> expect, ref int cases)
{
    var tmp = Path.Combine(Path.GetTempPath(), "dependency-audit-" + Guid.NewGuid().ToString("N"));
    try
    {
        const string Off = "<NuGetAudit>false</NuGetAudit>";
        foreach (var (rel, text) in new[]
        {
            ("src/A/A.csproj", Off), ("Directory.Build.props", Off), ("build/X.targets", Off),
            ("t/C.csproj.template", Off),
            ("t/Gen.cs", "\"" + Off + "\""), (".github/workflows/w.yml", "run: dotnet build -p:NuGetAudit=false"),
            ("src/B/B.csproj", "<NuGetAudit>true</NuGetAudit>"), ("src/A/obj/o.props", Off), ("src/A/bin/b.props", Off),
            ("artifacts/probe.csproj", Off), (Self, Off), ("docs/x.md", Off),
        })
        {
            var path = Path.Combine(tmp, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        var seen = string.Join(",", Setters(ReadScanned(tmp)));
        cases++;
        expect("the planted tree: " + seen, seen == ".github/workflows/w.yml,Directory.Build.props,build/X.targets,"
            + "src/A/A.csproj,t/C.csproj.template,t/Gen.cs", seen);
    }
    finally { Directory.Delete(tmp, true); }
}

enum Kind { Pass, Finding, Unavailable, Invalid }

record Verdict(Kind Kind, List<string> Messages, List<string>? WarningList = null)
{
    public List<string> Warnings => WarningList ?? [];
}
