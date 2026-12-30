#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
using System.Text.RegularExpressions;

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

if (args is ["source"]) return Source();
if (args is ["output", var log]) return Output(log);
if (args is ["self-test"]) return SelfTest();
Console.Error.WriteLine("usage: CapabilityCheck.cs source | output <log> | self-test");
return 2;

string[] ExceptionKeys() =>
    ["generator-diagnostics", "manifest-refusals", "build-properties", "nativeaot", "packaging"];

string[] ApprovedGaps() =>
[
    "capability.session-lock",
    "capability.array-parameter",
    "capability.null-safe-equality",
    "capability.key-preserving-row-lock",
    "capability.interval-arithmetic",
    "capability.named-lock",
    "capability.index-nulls-ordering",
    "capability.index-collation",
    "capability.vacuum",
    "capability.analyze",
    "capability.reindex",
    "capability.integrity-check",
    "capability.transaction-isolation",
    "capability.materialized-view",
    "capability.typed-json-key-index",
    "capability.exclusive-maintenance",
    "capability.online-index",
    "feature.pool-options",
    "feature.connection-urls",
    "feature.replica-reads",
    "feature.provider-extension",
    "feature.enum-columns",
    "feature.calculated-fields",
    "feature.upsert",
    "feature.streaming",
    "feature.joins",
    "feature.relation-loading",
    "feature.one-to-one",
    "feature.graph-save",
    "feature.orphans",
    "feature.trash-list",
    "feature.identifier-limits",
    "feature.schema-diff",
    "feature.development-schema-sync",
];

string Root()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
    throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
}

int Source()
{
    var fails = Judge(Disk(Root()));
    foreach (var message in fails) Console.Error.WriteLine("FAIL: " + message);
    if (fails.Count == 0)
        Console.WriteLine("PASS: the capability inventory agrees with the enum, the manifests, the demo and its README.");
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
        else rows.Add(new Row(cells[0], cells[1], cells[2], cells[4], cells[6], cells[7]));
    }
    return rows;
}

List<string> Named(List<Row> rows) => rows.Where(r => r.Chapters != None)
    .SelectMany(r => r.Chapters.Split(',')).Distinct().ToList();

List<string> Judge(Tree tree)
{
    var f = new List<string>();
    var rows = Rows(tree, f);
    if (rows.Count == 0) return f;
    var gaps = Lines(tree.Read(GapsFile) ?? "");
    Gaps(gaps, f);
    Completeness(rows, gaps, f);
    Printed(rows, tree, f);
    Census(rows, tree, f);
    Table(rows, tree, f);
    Evidence(rows, tree, f);
    return f;
}

void Gaps(List<string> gaps, List<string> f)
{
    foreach (var id in gaps.Except(ApprovedGaps()))
        f.Add($"{GapsFile} holds `{id}`, which is not an approved gap: the list only shrinks");
}

void Completeness(List<Row> rows, List<string> gaps, List<string> f)
{
    foreach (var row in rows.Where(r => r.Exception != None && !ExceptionKeys().Contains(r.Exception)))
        f.Add($"{row.Id}: `{row.Exception}` is not one of the five named exceptions");
    foreach (var row in rows.Where(r => r.Kind == "exception" && r.Exception == None))
        f.Add($"{row.Id}: an exception row names no exception key");
    foreach (var row in rows.Where(r => r.Chapters == None && r.Exception == None && !gaps.Contains(r.Id)))
        f.Add($"{row.Id}: no chapter, no named exception and no line on {GapsFile}");
}

void Printed(List<Row> rows, Tree tree, List<string> f)
{
    var printed = tree.Demo
        .SelectMany(path => Lines(tree.Read(path) ?? "")
            .Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .SelectMany(l => Regex.Matches(l, "\"(" + ChapterId + ")\\. "))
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
    var code = string.Join('\n', Lines(text).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
    var body = Regex.Match(code, @"enum\s+Capability\s*\{(?<body>[^}]*)\}").Groups["body"].Value;
    return body.Split(',').Select(v => v.Split('=')[0].Trim()).Where(v => v.Length > 0).ToList();
}

Dictionary<string, string> Levels(Tree tree, string manifest) => Lines(tree.Read(manifest) ?? "")
    .Select(l => l.Split('=')).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);

void Census(List<Row> rows, Tree tree, List<string> f)
{
    var values = EnumValues(tree.Read(EnumFile) ?? "");
    if (values.Count == 0) f.Add(EnumFile + " holds no Capability value that can be read");
    var sqlite = Levels(tree, SqliteManifest);
    var postgres = Levels(tree, PostgresManifest);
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

void Table(List<Row> rows, Tree tree, List<string> f)
{
    var listed = Lines(tree.Read(ReadmeFile) ?? "")
        .SkipWhile(l => l != ReadmeSection).Skip(1)
        .TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal))
        .Where(l => l.StartsWith('|'))
        .Select(l => l.Split('|')[1].Trim())
        .SelectMany(cell => cell.Split(" and "))
        .Where(id => Regex.IsMatch(id, "^" + ChapterId + "$"))
        .ToList();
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
};

Tree Memory(Dictionary<string, string> files) => new(
    p => files.GetValueOrDefault(p),
    p => files.ContainsKey(p)
        || files.Keys.Any(k => k.StartsWith(p + "/", StringComparison.Ordinal)
            && k.Contains(".csproj", StringComparison.Ordinal)),
    files.Keys.Where(k => k.StartsWith("demo/", StringComparison.Ordinal) && k.EndsWith(".cs", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal).ToList());

int SelfTest()
{
    var cases = new (string Name, (string File, string From, string? To)[] Edits, string Expect)[]
    {
        ("the good fixture", [], ""),
        ("a row with no chapter, exception or gap line", [(GapsFile, "feature.joins\n", "")],
            "feature.joins: no chapter, no named exception and no line"),
        ("a removed gap whose row got a chapter",
            [(GapsFile, "feature.joins\n", ""), (InventoryFile, "joins\td\t-", "joins\td\t2")], ""),
        ("an added gap", [(GapsFile, "", "feature.sharding\n")], "`feature.sharding`, which is not an approved gap"),
        ("no gap list while a row has no chapter", [(GapsFile, "", null)], "feature.joins: no chapter"),
        ("a chapter that no demo source prints", [("demo/Graph/Graph.cs", "16a. ", "16b. ")],
            "chapter 16a is named by the inventory and no demo source prints it"),
        ("a chapter printed only in a commented line", [("demo/Graph/Graph.cs", "Console", "// Console")],
            "chapter 16a is named by the inventory and no demo source prints it"),
        ("one printed id in two demo sources", [("demo/Program.cs", "", "Console.WriteLine(\"16a. again\");\n")],
            "chapter id 16a is printed by more than one demo source"),
        ("a Capability value with no provider row", [(EnumFile, "SessionLock,", "SessionLock,\n    Gamma,")],
            "the Capability value Gamma has no provider row"),
        ("a second provider row of one value",
            [(InventoryFile, "", "capability.alpha-two\tprovider\tAlpha\td\t1\t-\t-\tsqlite=Native postgres=None\n")],
            "Alpha has 2 provider rows"),
        ("a value that a manifest does not list", [(PostgresManifest, "SessionLock=Native\n", "")],
            "ormlite.capabilities.postgres.txt has no level for SessionLock"),
        ("a level changed in a manifest only", [(SqliteManifest, "Alpha=Native", "Alpha=Emulated")],
            "the provider row Alpha states `sqlite=Native postgres=None`"),
        ("an enum that cannot be read", [(EnumFile, "enum Capability", "enum Other")], "holds no Capability value"),
        ("an inventory chapter that the README table lacks", [(ReadmeFile, "2 and 16a", "2")],
            "chapter 16a is named by the inventory and is no row of the chapter table"),
        ("a README row that the inventory does not name", [(ReadmeFile, "| 1 | a |\n", "| 1 | a |\n| 3 | c |\n")],
            "lists chapter 3 and no inventory row names chapter 3"),
        ("no chapter table", [(ReadmeFile, "## What the demo shows", "## Other")], "has no chapter table"),
        ("an exception whose script is gone", [("scripts/PackCheck.cs", "", null)],
            "the alternative evidence `scripts/PackCheck.cs` does not exist"),
        ("an exception whose project is gone", [("tests/PackConsumer/Consumer.csproj.template", "", null)],
            "the alternative evidence `tests/PackConsumer` does not exist"),
        ("a sixth exception key",
            [(InventoryFile, "", "exception.sixth\texception\tsixth\td\t-\t-\tsixth\tscripts/PackCheck.cs\n")],
            "`sixth` is not one of the five named exceptions"),
        ("an inventory without its header", [(InventoryFile, "id\tkind", "id\tsort")], "header line"),
    };
    var failed = 0;
    foreach (var c in cases)
    {
        var files = Fixture();
        foreach (var (file, from, to) in c.Edits)
        {
            if (to is null) files.Remove(file);
            else if (from.Length == 0) files[file] += to;
            else if (files[file].Contains(from, StringComparison.Ordinal)) files[file] = files[file].Replace(from, to);
            else failed += Expect(c.Name, [$"the fixture {file} does not hold `{from}`"], "");
        }
        failed += Expect(c.Name, Judge(Memory(files)), c.Expect);
    }
    var logs = new (string Name, string? Log, string Expect)[]
    {
        ("a log with every chapter line", "1. a\n2. b\n16a. c\n", ""),
        ("a log without one chapter line", "1. a\n2. b\n", "chapter 16a: no line of the log"),
        ("a chapter id inside a line", "1. a\n2. b\nx 16a. c\n", "chapter 16a: no line of the log"),
        ("a longer id in place of a shorter one", "11. a\n2. b\n16a. c\n", "chapter 1: no line of the log"),
        ("no log file", null, "the log file does not exist"),
    };
    foreach (var c in logs) failed += Expect(c.Name, JudgeOutput(Memory(Fixture()), c.Log), c.Expect);
    var root = Path.Combine(Path.GetTempPath(), "capability-" + Guid.NewGuid().ToString("N"));
    try
    {
        foreach (var (file, text) in Fixture())
        {
            var path = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        failed += Expect("the good tree on disk", Judge(Disk(root)), "");
        File.Delete(Path.Combine(root, "tests/PackConsumer/Consumer.csproj.template"));
        failed += Expect("a project removed on disk", Judge(Disk(root)),
            "the alternative evidence `tests/PackConsumer` does not exist");
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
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

record Row(string Id, string Kind, string Name, string Chapters, string Exception, string Evidence);

record Tree(Func<string, string?> Read, Func<string, bool> Exists, List<string> Demo);
