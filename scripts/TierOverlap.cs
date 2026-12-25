#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
using System.Diagnostics;
using Project = (string Tier, string Name, System.Collections.Generic.List<string>? Tests);

if (args.Length == 1 && args[0] == "self-test") return SelfTest();
if (args.Length == 1 && args[0] == "check") return Check();
Console.Error.WriteLine("usage: TierOverlap.cs check | self-test");
return 2;

string[] Tiers() => ["Unit", "Integration"];

string[] Required() =>
[
    "tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj",
    "tests/Unit/Neemle.OrmLite.Tests.Unit.Ports/Neemle.OrmLite.Tests.Unit.Ports.csproj",
    "tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj",
    "tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj",
];

int Check()
{
    var root = "";
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null && root.Length == 0; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) root = d.FullName;
    if (root.Length == 0)
    {
        Console.Error.WriteLine("FAIL: Neemle.OrmLite.slnx is not found above the current directory");
        return 1;
    }
    var projects = Collect(root, ListTests);
    var fails = Judge(projects);
    foreach (var message in fails) Console.Error.WriteLine("FAIL: " + message);
    if (fails.Count > 0) return 1;
    foreach (var p in projects) Console.WriteLine($"{p.Tier}: {p.Name}: {p.Tests!.Count} test names");
    Console.WriteLine("PASS: no test is in both tiers.");
    return 0;
}

List<Project> Collect(string root, Func<string, string, List<string>?> list)
{
    var paths = Required().ToList();
    foreach (var tier in Tiers())
    {
        var folder = Path.Combine(root, "tests", tier);
        if (!Directory.Exists(folder)) continue;
        paths.AddRange(Directory.EnumerateFiles(folder, "*.csproj", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/'))
            .Where(p => !p.Split('/').Any(x => x is "bin" or "obj")));
    }
    return paths.Distinct().Order(StringComparer.Ordinal)
        .Select(p => (p.Split('/')[1], Path.GetFileNameWithoutExtension(p),
            File.Exists(Path.Combine(root, p)) ? list(root, p) : null))
        .ToList();
}

List<string>? ListTests(string root, string project)
{
    var assembly = Dotnet(root, "msbuild", project, "-getProperty:TargetPath", "-p:Configuration=Release").Trim();
    if (!File.Exists(assembly)) return null;
    var names = Path.GetTempFileName();
    try
    {
        Dotnet(root, "vstest", assembly, "--ListFullyQualifiedTests", "--ListTestsTargetPath:" + names);
        return File.ReadAllLines(names).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToList();
    }
    finally
    {
        File.Delete(names);
    }
}

string Dotnet(string root, params string[] arguments)
{
    var start = new ProcessStartInfo("dotnet", arguments) { WorkingDirectory = root, RedirectStandardOutput = true };
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0
        ? output
        : throw new InvalidOperationException($"`dotnet {string.Join(' ', arguments)}` exited {process.ExitCode}: {output}");
}

List<string> Judge(List<Project> projects)
{
    var f = new List<string>();
    foreach (var p in projects.Where(p => p.Tests is null))
        f.Add($"the project {p.Name} of the {p.Tier} tier is missing: no project file or no Release assembly");
    foreach (var p in projects.Where(p => p.Tests is { Count: 0 }))
        f.Add($"the project {p.Name} of the {p.Tier} tier lists no test");
    var prefixes = projects.Select(p => p.Name + ".").OrderByDescending(x => x.Length).ToList();
    string Relative(string project, string name)
    {
        var own = project + ".";
        var prefix = name.StartsWith(own, StringComparison.Ordinal)
            ? own
            : prefixes.FirstOrDefault(x => name.StartsWith(x, StringComparison.Ordinal)) ?? "";
        return name[prefix.Length..];
    }
    var byTier = Tiers().Select(tier => projects.Where(p => p.Tier == tier)
        .SelectMany(p => (p.Tests ?? []).Select(test => (Key: Relative(p.Name, test), Test: test)))
        .GroupBy(x => x.Key, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.First().Test, StringComparer.Ordinal)).ToList();
    for (var k = 0; k < byTier.Count; k++)
        if (byTier[k].Count == 0) f.Add($"the {Tiers()[k]} tier holds no test");
    foreach (var name in byTier[0].Keys.Where(byTier[1].ContainsKey).Order(StringComparer.Ordinal))
        f.Add($"`{name}` is a test of both tiers: {byTier[0][name]} and {byTier[1][name]}");
    return f;
}

int SelfTest()
{
    const string unit = "Neemle.OrmLite.Tests.Unit";
    const string ports = "Neemle.OrmLite.Tests.Unit.Ports";
    const string harness = "Neemle.OrmLite.Tests.Unit.Roslyn14";
    const string integration = "Neemle.OrmLite.Tests.Integration";
    Dictionary<string, List<string>?> Good() => new()
    {
        [unit] = [unit + ".A.First", unit + ".Sub.B.First"],
        [ports] = [ports + ".P.First"],
        [harness] = [harness + ".H.First"],
        [integration] = [integration + ".C.First"],
    };
    var cases = new (string Name, Action<Dictionary<string, List<string>?>> Tweak, string Expect)[]
    {
        ("two disjoint tiers", t => { }, ""),
        ("a Unit test copied into Integration with its namespace unchanged",
            t => t[integration]!.Add(unit + ".A.First"), "`A.First` is a test of both tiers"),
        ("one class path and method under the namespace of each tier",
            t => t[integration]!.Add(integration + ".Sub.B.First"), "`Sub.B.First` is a test of both tiers"),
        ("a test of the ports project in Integration too",
            t => t[integration]!.Add(integration + ".P.First"), "`P.First` is a test of both tiers"),
        ("one class under a namespace that repeats the name of another project",
            t => { t[unit]!.Add(unit + ".Ports.X.First"); t[integration]!.Add(integration + ".Ports.X.First"); },
            "`Ports.X.First` is a test of both tiers"),
        ("a test of the Roslyn harness in Integration too",
            t => t[integration]!.Add(integration + ".H.First"), "`H.First` is a test of both tiers"),
        ("one class with another method in each tier", t => t[integration]!.Add(integration + ".A.Second"), ""),
        ("one name in two projects of one tier", t => t[ports]!.Add(ports + ".A.First"), ""),
        ("an empty Unit tier",
            t => { t[unit] = []; t[ports] = []; t[harness] = []; }, "the Unit tier holds no test"),
        ("an empty Integration tier", t => t[integration] = [], "the Integration tier holds no test"),
        ("a project that lists nothing", t => t[ports] = [], ports + " of the Unit tier lists no test"),
        ("a project with no Release assembly", t => t[harness] = null, harness + " of the Unit tier is missing"),
    };
    var failed = 0;
    foreach (var c in cases)
    {
        var tests = Good();
        c.Tweak(tests);
        var projects = tests.Select(p => (p.Key == integration ? "Integration" : "Unit", p.Key, p.Value)).ToList();
        failed += Expect(c.Name, Judge(projects), c.Expect);
    }
    var disk = new (string Name, Action<string> Tweak, string Expect)[]
    {
        ("the good tree", r => { }, ""),
        ("a missing project file", r => File.Delete(Path.Combine(r, Required()[1])), ports + " of the Unit tier is missing"),
        ("a missing Integration project", r => File.Delete(Path.Combine(r, Required()[3])),
            integration + " of the Integration tier is missing"),
        ("a further project of a tier folder is compared", r => Put(r, "tests/Integration/X/X.csproj"),
            "`A.First` is a test of both tiers"),
    };
    foreach (var c in disk)
    {
        var root = Path.Combine(Path.GetTempPath(), "tieroverlap-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var path in Required()) Put(root, path);
            c.Tweak(root);
            var good = Good();
            var projects = Collect(root, (_, p) => good.GetValueOrDefault(Path.GetFileNameWithoutExtension(p))
                ?? [unit + ".A.First"]);
            failed += Expect(c.Name, Judge(projects), c.Expect);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
    Console.WriteLine($"self-test: {cases.Length + disk.Length} cases, {failed} failed");
    return failed == 0 ? 0 : 1;
}

void Put(string root, string relative)
{
    var path = Path.Combine(root, relative);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, "");
}

int Expect(string name, List<string> fails, string expect)
{
    var ok = expect.Length == 0 ? fails.Count == 0 : fails.Any(m => m.Contains(expect, StringComparison.Ordinal));
    if (!ok)
        Console.Error.WriteLine($"SELF-TEST FAIL: {name}: expected `{expect}`, got: "
            + (fails.Count == 0 ? "none" : string.Join(" | ", fails)));
    return ok ? 0 : 1;
}
