#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
using System.Text;
using System.Text.RegularExpressions;
using Row = (string Id, string Kind, string Name, string Chapters, string Exception, string Evidence);
using Case = (string Name, (string File, string From, string To)[] Edits, string Expect);

const string InventoryFile = "tests/capability-inventory.tsv";
const string GapsFile = "tests/capability-gaps.txt";
const string EnumFile = "src/Runtime/Capability.cs";
const string SqliteManifest = "src/Sqlite/assets/ormlite.capabilities.sqlite.txt";
const string PostgresManifest = "src/Postgres/assets/ormlite.capabilities.postgres.txt";
const string ReadmeFile = "demo/README.md";
const string ReadmeSection = "## What the demo shows";
const string Header = "id\tkind\tname\tdocs\tchapters\tsurface\texception\tevidence";
const string None = "-";
const string ChapterId = "[1-9][0-9]*[a-z]{0,2}";
const string Pins = "pins";
const string Removed = "<removed>";

if (args is ["source"]) return Source();
if (args is ["output", var log]) return Output(log);
if (args is ["self-test"]) return SelfTest();
Console.Error.WriteLine("usage: CapabilityCheck.cs source | output <log> | self-test");
return 2;

string[] ExceptionKeys() =>
    ["generator-diagnostics", "manifest-refusals", "build-properties", "nativeaot", "packaging"];

string[] ApprovedGaps() =>
[
    "capability.session-lock", "capability.array-parameter", "capability.null-safe-equality",
    "capability.key-preserving-row-lock", "capability.interval-arithmetic", "capability.named-lock",
    "capability.index-nulls-ordering", "capability.index-collation", "capability.integrity-check",
    "capability.typed-json-key-index", "capability.exclusive-maintenance", "capability.online-index",
    "feature.provider-extension", "feature.enum-columns", "feature.calculated-fields", "feature.upsert",
    "feature.streaming", "feature.relation-loading", "feature.one-to-one", "feature.trash-list",
    "feature.identifier-limits", "feature.schema-diff",
];

string Root()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
    throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
}

int Source()
{
    var fails = Judge(Disk(Root()), ApprovedGaps());
    foreach (var message in fails) Console.Error.WriteLine("FAIL: " + message);
    if (fails.Count == 0)
        Console.WriteLine("PASS: the capability inventory agrees with the enum, the manifests, the demo "
            + "and its README.");
    return fails.Count == 0 ? 0 : 1;
}

int Output(string path)
{
    var fails = JudgeOutput(Disk(Root()), File.Exists(path) ? File.ReadAllText(path) : null);
    foreach (var message in fails) Console.Error.WriteLine("FAIL: " + message);
    if (fails.Count == 0) Console.WriteLine("PASS: the log holds the numbered line of every named chapter.");
    return fails.Count == 0 ? 0 : 1;
}

Tree Disk(string root)
{
    string At(string relative) => Path.Combine(root, relative);
    var demo = Directory.Exists(At("demo"))
        ? Directory.EnumerateFiles(At("demo"), "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.Split('/').Any(x => x is "bin" or "obj"))
            .Order(StringComparer.Ordinal).ToList()
        : [];
    return new Tree(
        p => File.Exists(At(p)) ? File.ReadAllText(At(p)) : null,
        p => File.Exists(At(p))
            || (Directory.Exists(At(p)) && Directory.EnumerateFiles(At(p), "*.csproj*").Any()),
        demo);
}

List<string> Lines(string text) =>
    text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();

List<Row> Rows(Tree tree, List<string> f)
{
    var lines = Lines(tree.Read(InventoryFile) ?? "");
    if (lines.Count < 2 || lines[0] != Header)
    {
        f.Add(InventoryFile + " is missing, holds no row or does not start with the header line");
        return [];
    }
    var rows = new List<Row>();
    foreach (var line in lines.Skip(1))
    {
        var cells = line.Split('\t');
        if (cells.Length != 8) f.Add($"{InventoryFile}: a row has {cells.Length} cells, not 8: {line}");
        else rows.Add((cells[0], cells[1], cells[2], cells[4], cells[6], cells[7]));
    }
    return rows;
}

List<string> Named(List<Row> rows) => rows.Where(r => r.Chapters != None)
    .SelectMany(r => r.Chapters.Split(',')).Distinct().ToList();

List<string> Judge(Tree tree, IEnumerable<string> approved)
{
    var f = new List<string>();
    var rows = Rows(tree, f);
    if (rows.Count == 0) return f;
    var gaps = Lines(tree.Read(GapsFile) ?? "");
    Gaps(gaps, approved, f);
    Completeness(rows, gaps, f);
    Printed(rows, tree, f);
    Census(rows, tree, f);
    Table(rows, tree, f);
    Evidence(rows, tree, f);
    return f;
}

void Gaps(List<string> gaps, IEnumerable<string> approved, List<string> f)
{
    foreach (var id in gaps.Except(approved))
        f.Add($"{GapsFile} holds `{id}`, which is not an approved gap: the list only shrinks");
    foreach (var id in approved.Except(gaps))
        f.Add($"the approved gap `{id}` is no line of {GapsFile}: a closed gap loses its pin in the same change");
}

void Completeness(List<Row> rows, List<string> gaps, List<string> f)
{
    foreach (var row in rows.Where(r => r.Exception != None && !ExceptionKeys().Contains(r.Exception)))
        f.Add($"{row.Id}: `{row.Exception}` is not one of the five named exceptions");
    foreach (var row in rows.Where(r => r.Exception != None
                 && (r.Kind != "exception" || r.Id != "exception." + r.Exception)))
        f.Add($"{row.Id}: the key `{row.Exception}` needs kind `exception` and the id `exception.{row.Exception}`");
    foreach (var row in rows.Where(r => r.Kind == "exception" && r.Exception == None))
        f.Add($"{row.Id}: an exception row names no exception key");
    foreach (var row in rows.Where(r => r.Chapters == None && r.Exception == None && !gaps.Contains(r.Id)))
        f.Add($"{row.Id}: no chapter, no named exception and no line on {GapsFile}");
}

string Stripped(string text)
{
    var kept = new StringBuilder();
    Code(text, 0, kept, false);
    return kept.ToString();
}

int Code(string text, int at, StringBuilder kept, bool hole)
{
    var comment = new Regex(@"\G(//[^\n]*|/\*[\s\S]*?(\*/|\z))");
    var literal = new Regex("\\G((\"{3,})[\\s\\S]*?\\2|@\"([^\"]|\"\")*\"|"
        + "\"(\\\\.|[^\"\\\\\n])*\"|'(\\\\.|[^'\\\\\n])+')");
    var interpolation = new Regex("\\G(\\$@|@\\$|\\$)\"(?!\"\")");
    var depth = 0;
    while (at < text.Length)
    {
        if (comment.Match(text, at) is { Success: true } note) { kept.Append(' '); at += note.Length; }
        else if (interpolation.Match(text, at) is { Success: true } open) at = Interpolated(text, open, kept);
        else if (literal.Match(text, at) is { Success: true } whole) { kept.Append(whole.Value); at += whole.Length; }
        else if (hole && depth == 0 && text[at] == '}') return at;
        else if (hole && depth == 0 && Formats(text, at)) return Format(text, at, kept);
        else
        {
            depth += Nesting(text[at]);
            kept.Append(text[at++]);
        }
    }
    return at;
}

int Nesting(char c) => c is '{' or '(' or '[' ? 1 : c is '}' or ')' or ']' ? -1 : 0;

bool Formats(string text, int at) =>
    text[at] == ':' && text[at - 1] != ':' && (at + 1 >= text.Length || text[at + 1] != ':');

int Format(string text, int at, StringBuilder kept)
{
    var close = text.IndexOf('}', at);
    var end = close < 0 ? text.Length : close;
    kept.Append(text, at, end - at);
    return end;
}

int Interpolated(string text, Match open, StringBuilder kept)
{
    var part = new Regex(open.Value.Contains('@')
        ? "\\G(\\{\\{|\"\"|[^\"{])"
        : "\\G(\\{\\{|\\\\.|[^\"\\\\{])");
    kept.Append(open.Value);
    var at = open.Index + open.Length;
    while (at < text.Length)
    {
        if (part.Match(text, at) is { Success: true } plain) { kept.Append(plain.Value); at += plain.Length; }
        else if (text[at] == '{')
        {
            kept.Append('{');
            at = Code(text, at + 1, kept, true);
        }
        else
        {
            kept.Append(text[at]);
            return at + 1;
        }
    }
    return at;
}

void Printed(List<Row> rows, Tree tree, List<string> f)
{
    var printed = tree.Demo
        .SelectMany(path => Regex.Matches(Stripped(tree.Read(path) ?? ""), "\"(" + ChapterId + ")\\. ")
            .Select(m => (Id: m.Groups[1].Value, Path: path)))
        .Distinct()
        .ToLookup(x => x.Id, x => x.Path);
    foreach (var id in Named(rows).Where(id => !printed.Contains(id)))
        f.Add($"chapter {id} is named by the inventory and no demo source prints it");
    foreach (var group in printed.Where(g => g.Count() > 1))
        f.Add($"chapter id {group.Key} is printed by more than one demo source: {string.Join(", ", group)}");
}

List<string> EnumValues(string text)
{
    var body = Regex.Match(Stripped(text), @"enum\s+Capability\s*\{(?<body>[^}]*)\}").Groups["body"].Value;
    return body.Split(',').Select(v => v.Split('=')[0].Trim()).Where(v => v.Length > 0).ToList();
}

Dictionary<string, string> Levels(Tree tree, string manifest, List<string> f)
{
    var levels = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var parts in Lines(tree.Read(manifest) ?? "").Select(l => l.Split('=')).Where(p => p.Length == 2))
        if (!levels.TryAdd(parts[0], parts[1])) f.Add($"the manifest {manifest} states {parts[0]} more than once");
    return levels;
}

void Census(List<Row> rows, Tree tree, List<string> f)
{
    var values = EnumValues(tree.Read(EnumFile) ?? "");
    if (values.Count == 0) f.Add(EnumFile + " holds no Capability value that can be read");
    var sqlite = Levels(tree, SqliteManifest, f);
    var postgres = Levels(tree, PostgresManifest, f);
    var providers = rows.Where(r => r.Kind == "provider").ToList();
    foreach (var value in values.Concat(providers.Select(r => r.Name)).Distinct())
    {
        var own = providers.Where(r => r.Name == value).ToList();
        if (own.Count == 0) f.Add($"the Capability value {value} has no provider row");
        if (own.Count > 1) f.Add($"the Capability value {value} has {own.Count} provider rows, not one");
        var hasSqlite = sqlite.TryGetValue(value, out var s);
        var hasPostgres = postgres.TryGetValue(value, out var p);
        if (!hasSqlite) f.Add($"the manifest {SqliteManifest} has no level for {value}");
        if (!hasPostgres) f.Add($"the manifest {PostgresManifest} has no level for {value}");
        if (!hasSqlite || !hasPostgres) continue;
        var stated = $"sqlite={s} postgres={p}";
        foreach (var row in own.Where(r => r.Evidence != stated))
            f.Add($"the provider row {value} states `{row.Evidence}`, the manifests state `{stated}`");
    }
}

List<string> TableLines(string text) =>
    text.Split('\n').Select(l => l.Trim())
        .SkipWhile(l => l != ReadmeSection).Skip(1)
        .TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal))
        .SkipWhile(l => !l.StartsWith('|'))
        .TakeWhile(l => l.Length > 0 && !l.StartsWith('#'))
        .ToList();

List<string> Listed(Tree tree, List<string> f)
{
    var rows = TableLines(tree.Read(ReadmeFile) ?? "").Skip(2).ToList();
    foreach (var row in rows.Where(r => !r.StartsWith('|')))
        f.Add($"the chapter table of {ReadmeFile} has a row without a leading pipe: `{row}`");
    var listed = new List<string>();
    foreach (var cell in rows.Where(r => r.StartsWith('|')).Select(r => r.Split('|')[1].Trim()))
    {
        var ids = cell.Split(" and ");
        if (ids.All(id => Regex.IsMatch(id, "^" + ChapterId + "$"))) listed.AddRange(ids);
        else f.Add($"the chapter table of {ReadmeFile} has the cell `{cell}`, which is not a chapter id");
    }
    return listed;
}

void Table(List<Row> rows, Tree tree, List<string> f)
{
    var listed = Listed(tree, f);
    if (listed.Count == 0)
    {
        f.Add($"{ReadmeFile} has no chapter table below `{ReadmeSection}`");
        return;
    }
    foreach (var group in listed.GroupBy(id => id).Where(g => g.Count() > 1))
        f.Add($"the chapter table of {ReadmeFile} lists chapter {group.Key} more than once");
    var named = Named(rows);
    foreach (var id in named.Except(listed))
        f.Add($"chapter {id} is named by the inventory and is no row of the chapter table of {ReadmeFile}");
    foreach (var id in listed.Distinct().Except(named))
        f.Add($"the chapter table of {ReadmeFile} lists chapter {id} and no inventory row names chapter {id}");
}

void Evidence(List<Row> rows, Tree tree, List<string> f)
{
    foreach (var row in rows.Where(r => r.Exception != None))
    {
        var paths = row.Evidence.Split(' ').Where(p => p.Length > 0 && p != None).ToList();
        if (paths.Count == 0) f.Add($"{row.Id}: the exception holds no alternative evidence");
        foreach (var path in paths.Where(p => !tree.Exists(p)))
            f.Add($"{row.Id}: the alternative evidence `{path}` does not exist");
    }
}

List<string> JudgeOutput(Tree tree, string? log)
{
    var f = new List<string>();
    var named = Named(Rows(tree, f));
    if (log is null) f.Add("the log file does not exist");
    else if (named.Count == 0) f.Add("the inventory names no chapter, so the log cannot be judged");
    else
    {
        var lines = Lines(log);
        foreach (var id in named.Where(id => !lines.Any(l => l.StartsWith(id + ". ", StringComparison.Ordinal))))
            f.Add($"chapter {id}: no line of the log starts with `{id}. `");
    }
    return f;
}

Dictionary<string, string> Fixture() => new(StringComparer.Ordinal)
{
    [InventoryFile] = string.Join('\n',
        Header,
        "capability.alpha\tprovider\tAlpha\td\t1,16a\t-\t-\tsqlite=Native postgres=None",
        "capability.session-lock\tprovider\tSessionLock\td\t-\t-\t-\tsqlite=None postgres=Native",
        "feature.extra\tfeature\textra\td\t2\t-\t-\t-",
        "feature.joins\tfeature\tjoins\td\t-\t-\t-\t-",
        "exception.packaging\texception\tpackaging\td\t-\t-\tpackaging\ttests/PackConsumer scripts/PackCheck.cs",
        ""),
    [GapsFile] = "capability.session-lock\nfeature.joins\n",
    [EnumFile] = "public enum Capability\n{\n    Alpha,\n    SessionLock,\n}\n",
    [SqliteManifest] = "Alpha=Native\nSessionLock=None\nMaxIdentifierBytes=1\n",
    [PostgresManifest] = "Alpha=None\nSessionLock=Native\n",
    [ReadmeFile] = "# Demo\n\n## What the demo shows\n\n| Step | What happens |\n| --- | --- |\n| 1 | a |\n"
        + "| 2 and 16a | b |\n\n## Next\n\n| 9 | not a chapter row |\n",
    ["demo/Program.cs"] = "Console.WriteLine($\"1. one\");\nConsole.WriteLine(\"2. two\");\n",
    ["demo/Graph/Graph.cs"] = "Console.WriteLine($\"16a. graph\");\n",
    ["tests/PackConsumer/Consumer.csproj.template"] = "",
    ["scripts/PackCheck.cs"] = "",
    [Pins] = "capability.session-lock\nfeature.joins\n",
};

Tree Memory(Dictionary<string, string> files) => new(
    p => files.GetValueOrDefault(p),
    p => files.ContainsKey(p)
        || files.Keys.Any(k => k.StartsWith(p + "/", StringComparison.Ordinal)
            && k.Contains(".csproj", StringComparison.Ordinal)),
    files.Keys
        .Where(k => k.StartsWith("demo/", StringComparison.Ordinal) && k.EndsWith(".cs", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal).ToList());

Case[] GapCases() =>
[
    ("the good fixture", [], ""),
    ("a row with no chapter, exception or gap line", [(GapsFile, "feature.joins\n", "")],
        "feature.joins: no chapter, no named exception and no line"),
    ("a closed gap whose pin is removed",
        [(GapsFile, "feature.joins\n", ""), (InventoryFile, "joins\td\t-", "joins\td\t2"),
            (Pins, "feature.joins\n", "")], ""),
    ("a closed gap whose pin stays",
        [(GapsFile, "feature.joins\n", ""), (InventoryFile, "joins\td\t-", "joins\td\t2")],
        "the approved gap `feature.joins` is no line"),
    ("a gap reopened after its pin is gone", [(Pins, "feature.joins\n", "")],
        "`feature.joins`, which is not an approved gap"),
    ("an added gap", [(GapsFile, "", "feature.sharding\n")], "`feature.sharding`, which is not an approved gap"),
    ("no gap list while a row has no chapter", [(GapsFile, "", Removed)], "feature.joins: no chapter"),
];

Case[] PrintCases() =>
[
    ("a chapter that no demo source prints", [("demo/Graph/Graph.cs", "16a. ", "16b. ")],
        "chapter 16a is named by the inventory and no demo source prints it"),
    ("a chapter printed only in a commented line", [("demo/Graph/Graph.cs", "Console", "// Console")],
        "chapter 16a is named by the inventory and no demo source prints it"),
    ("a chapter printed only in a block comment",
        [("demo/Graph/Graph.cs", "Console", "/* Console"), ("demo/Graph/Graph.cs", "\n", " */\n")],
        "chapter 16a is named by the inventory and no demo source prints it"),
    ("a print after strings that hold comment marks",
        [("demo/Graph/Graph.cs", "Console", "var u = \"//\" + \"/*\" + @\"\\\" + '\"' + \"//\"; Console")], ""),
    ("a print after comment marks in a verbatim and a raw string",
        [("demo/Graph/Graph.cs", "Console", "var u = @\"a \"\"/*\" + \"\"\"\" /* \"\"\"; Console")], ""),
    ("a print after comment marks inside an interpolation hole",
        [("demo/Graph/Graph.cs", "Console", "var u = $\"{(1 > 0 ? \"//\" : \"/*\")}\"; Console")], ""),
    ("a print after verbatim strings that end in a backslash",
        [("demo/Graph/Graph.cs", "Console", "var u = @\"\\\" + \"/*\"; Console")], ""),
    ("a print after a $@ string that ends in a backslash",
        [("demo/Graph/Graph.cs", "Console", "var u = $@\"\\\" + \"/*\"; Console")], ""),
    ("a print after a @$ string that ends in a backslash",
        [("demo/Graph/Graph.cs", "Console", "var u = @$\"\\\" + \"/*\"; Console")], ""),
    ("a print after a block comment mark in a format clause",
        [("demo/Graph/Graph.cs", "Console", "var u = $\"{1:/*}\"; Console")], ""),
    ("a print after a line comment mark in a format clause",
        [("demo/Graph/Graph.cs", "Console", "var u = $\"{(1 > 0 ? 1 : 2),3:0//}\"; Console")], ""),
    ("a commented print after a qualified name in a hole",
        [("demo/Graph/Graph.cs", "Console", "var u = $\"{global::System.Math.PI}\"; // Console")],
        "chapter 16a is named by the inventory and no demo source prints it"),
    ("one printed id in two demo sources", [("demo/Program.cs", "", "Console.WriteLine(\"16a. again\");\n")],
        "chapter id 16a is printed by more than one demo source"),
];

Case[] CensusCases() =>
[
    ("a Capability value with no provider row", [(EnumFile, "SessionLock,", "SessionLock,\n    Gamma,")],
        "the Capability value Gamma has no provider row"),
    ("a value after a block comment with a brace", [(EnumFile, "SessionLock,", "SessionLock,\n /* } */ Gamma,")],
        "the Capability value Gamma has no provider row"),
    ("a value after a trailing comment with a brace", [(EnumFile, "SessionLock,", "SessionLock, // }\n Gamma,")],
        "the Capability value Gamma has no provider row"),
    ("a second provider row of one value",
        [(InventoryFile, "", "capability.alpha-two\tprovider\tAlpha\td\t1\t-\t-\tsqlite=Native postgres=None\n")],
        "Alpha has 2 provider rows"),
    ("a value that the PostgreSQL manifest does not list", [(PostgresManifest, "SessionLock=Native\n", "")],
        "ormlite.capabilities.postgres.txt has no level for SessionLock"),
    ("a value that the SQLite manifest does not list", [(SqliteManifest, "SessionLock=None\n", "")],
        "ormlite.capabilities.sqlite.txt has no level for SessionLock"),
    ("a manifest key stated twice", [(SqliteManifest, "", "Alpha=Native\n")],
        "ormlite.capabilities.sqlite.txt states Alpha more than once"),
    ("a level changed in a manifest only", [(SqliteManifest, "Alpha=Native", "Alpha=Emulated")],
        "the provider row Alpha states `sqlite=Native postgres=None`"),
    ("an enum that cannot be read", [(EnumFile, "enum Capability", "enum Other")], "holds no Capability value"),
];

Case[] TableCases() =>
[
    ("an inventory chapter that the README table lacks", [(ReadmeFile, "2 and 16a", "2")],
        "chapter 16a is named by the inventory and is no row of the chapter table"),
    ("a README row that the inventory does not name", [(ReadmeFile, "| 1 | a |\n", "| 1 | a |\n| 3 | c |\n")],
        "lists chapter 3 and no inventory row names chapter 3"),
    ("an indented README row", [(ReadmeFile, "| 1 | a |\n", "| 1 | a |\n  | 3 | c |\n")],
        "lists chapter 3 and no inventory row names chapter 3"),
    ("a README cell that is no chapter id", [(ReadmeFile, "| 1 | a |\n", "| 1 | a |\n| **3** | c |\n")],
        "has the cell `**3**`, which is not a chapter id"),
    ("a chapter listed twice", [(ReadmeFile, "| 1 | a |\n", "| 1 | a |\n| 1 | c |\n")],
        "lists chapter 1 more than once"),
    ("no chapter table", [(ReadmeFile, "## What the demo shows", "## Other")], "has no chapter table"),
    ("a README row without a leading pipe", [(ReadmeFile, "| 1 | a |\n", "| 1 | a |\n3 | c |\n")],
        "has a row without a leading pipe"),
    ("a pipe in a subsection after the table", [(ReadmeFile, "\n## Next", "\n### More\n\ncat a | sort\n\n## Next")], ""),
    ("a heading right after the table", [(ReadmeFile, "| b |\n\n", "| b |\n### More | less\n\n")], ""),
];

Case[] ExceptionCases() =>
[
    ("an exception whose script is gone", [("scripts/PackCheck.cs", "", Removed)],
        "the alternative evidence `scripts/PackCheck.cs` does not exist"),
    ("an exception whose project is gone", [("tests/PackConsumer/Consumer.csproj.template", "", Removed)],
        "the alternative evidence `tests/PackConsumer` does not exist"),
    ("an exception with no evidence", [(InventoryFile, "tests/PackConsumer scripts/PackCheck.cs", "-")],
        "the exception holds no alternative evidence"),
    ("a sixth exception key",
        [(InventoryFile, "", "exception.sixth\texception\tsixth\td\t-\t-\tsixth\tscripts/PackCheck.cs\n")],
        "`sixth` is not one of the five named exceptions"),
    ("a feature row that carries a key",
        [(InventoryFile, "d\t2\t-\t-\t-", "d\t2\t-\tpackaging\tscripts/PackCheck.cs")],
        "feature.extra: the key `packaging` needs kind `exception`"),
    ("a key on a row of another id", [(InventoryFile, "exception.packaging", "exception.other")],
        "exception.other: the key `packaging` needs kind `exception`"),
    ("an exception row with no key", [(InventoryFile, "-\tpackaging\ttests", "-\t-\ttests")],
        "an exception row names no exception key"),
    ("an inventory without its header", [(InventoryFile, "id\tkind", "id\tsort")], "header line"),
    ("a row with a wrong cell count", [(InventoryFile, "", "feature.short\tfeature\n")], "cells, not 8"),
];

(string Name, (string File, string From, string To)[] Edits, string? Log, string Expect)[] OutputCases()
{
    const string full = "1. a\n2. b\n16a. c\n";
    return
    [
        ("a log with every chapter line", [], full, ""),
        ("a log without one chapter line", [], "1. a\n2. b\n", "chapter 16a: no line of the log"),
        ("a chapter id inside a line", [], "1. a\n2. b\nx 16a. c\n", "chapter 16a: no line of the log"),
        ("a longer id in place of a shorter one", [], "11. a\n2. b\n16a. c\n", "chapter 1: no line of the log"),
        ("no log file", [], null, "the log file does not exist"),
        ("a log judged without the header", [(InventoryFile, "id\tkind", "id\tsort")], full, "header line"),
        ("a log judged with a short row", [(InventoryFile, "", "feature.short\tfeature\n")], full, "cells, not 8"),
        ("an inventory that names no chapter",
            [(InventoryFile, "1,16a", "-"), (InventoryFile, "d\t2", "d\t-")], full, "names no chapter"),
    ];
}

Dictionary<string, string> Edited((string File, string From, string To)[] edits, List<string> absent)
{
    var files = Fixture();
    foreach (var (file, from, to) in edits)
    {
        if (to == Removed) files.Remove(file);
        else if (from.Length == 0) files[file] += to;
        else if (files[file].Contains(from, StringComparison.Ordinal)) files[file] = files[file].Replace(from, to);
        else absent.Add($"the fixture {file} does not hold `{from}`");
    }
    return files;
}

int SourceCase(Case c)
{
    var absent = new List<string>();
    var files = Edited(c.Edits, absent);
    return Expect(c.Name, absent, "") + Expect(c.Name, Judge(Memory(files), Lines(files[Pins])), c.Expect);
}

int OutputCase((string Name, (string File, string From, string To)[] Edits, string? Log, string Expect) c)
{
    var absent = new List<string>();
    var files = Edited(c.Edits, absent);
    return Expect(c.Name, absent, "") + Expect(c.Name, JudgeOutput(Memory(files), c.Log), c.Expect);
}

int DiskCases()
{
    var root = Path.Combine(Path.GetTempPath(), "capability-" + Guid.NewGuid().ToString("N"));
    try
    {
        foreach (var (file, text) in Fixture())
        {
            var path = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        var pins = Lines(Fixture()[Pins]);
        var failed = Expect("the good tree on disk", Judge(Disk(root), pins), "");
        File.Delete(Path.Combine(root, "tests/PackConsumer/Consumer.csproj.template"));
        return failed + Expect("a project removed on disk", Judge(Disk(root), pins),
            "the alternative evidence `tests/PackConsumer` does not exist");
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
}

int SelfTest()
{
    Case[] cases = [.. GapCases(), .. PrintCases(), .. CensusCases(), .. TableCases(), .. ExceptionCases()];
    var logs = OutputCases();
    var failed = cases.Sum(SourceCase) + logs.Sum(OutputCase) + DiskCases();
    Console.WriteLine($"self-test: {cases.Length + logs.Length + 2} cases, {failed} failed");
    return failed == 0 ? 0 : 1;
}

int Expect(string name, List<string> fails, string expect)
{
    var ok = expect.Length == 0 ? fails.Count == 0 : fails.Any(m => m.Contains(expect, StringComparison.Ordinal));
    if (!ok)
        Console.Error.WriteLine($"SELF-TEST FAIL: {name}: expected `{expect}`, got: "
            + (fails.Count == 0 ? "none" : string.Join(" | ", fails)));
    return ok ? 0 : 1;
}

record Tree(Func<string, string?> Read, Func<string, bool> Exists, List<string> Demo);
