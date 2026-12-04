#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
// Tier-root structure guard check (ORML-317, ORML-161 AD3). build/TestTierGuard.targets, imported by the root
// Directory.Build.targets, fails the build of a test project (IsTestProject) that is not under tests/Unit/ or
// tests/Integration/ and not in the closed legacy set {tests/Tests, tests/Ports.Tests}, and fails the build when a
// legacy entry has no project. This script proves that on planted projects and on the real ones.
//   self-test   builds a throwaway copy of the guard in a temporary folder outside the repository (the working tree is
//               never written) and expects: the two tier projects and both legacy projects pass; a test project
//               directly under tests/, one under demo/ and one under examples/ fail with the message naming the two
//               tier roots; a test project that is not a test project (no IsTestProject) outside the tiers passes;
//               a legacy entry without a project fails (the stale-entry case); the real Directory.Build.targets
//               imports the guard and the target keys on IsTestProject
//   check       the tier projects (found under the two tier folders) and the legacy projects (read from the targets file) pass the real guard and really are
//               test projects (so the guard is not vacuous for them); no other project of the repository (the four
//               NativeAOT consumers, PackConsumer, demo/) mentions Microsoft.NET.Test.Sdk or IsTestProject
//   dotnet run scripts/TierRootGuard.cs -- self-test | check          exit 0 pass, 1 failure, 2 usage
// scripts/StageShape.cs requires the two steps of the ci.yml static stage (1 static) that run this script.
using System.Diagnostics;

const string Target = "OrmLiteTestTierGuard";
string[] TierFolders = ["tests/Unit", "tests/Integration"];
const string Stub = """
    <Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup>
        <TargetFramework>net10.0</TargetFramework>
        {0}
      </PropertyGroup>
    </Project>
    """;
// Neither list is written here: the legacy set is read from the OrmLiteLegacyTestProjects property of the targets file (the one
// place that holds it), and the tier projects are the project files found under the two tier folders.
string[] LegacyProjects = LegacyFolders().Select(f => f + "/" + Path.GetFileName(f) + ".csproj").ToArray();
string[] TierProjects = TierFolders.SelectMany(TierProjectsOf).ToArray();

if (args.Length == 1 && args[0] == "self-test") return SelfTest();
if (args.Length == 1 && args[0] == "check") return Check();
Console.Error.WriteLine("usage: TierRootGuard.cs self-test | check");
return 2;

string[] LegacyFolders()
{
    var targets = System.Xml.Linq.XDocument.Load(Path.Combine(Root(), "build", "TestTierGuard.targets"));
    var value = targets.Descendants("OrmLiteLegacyTestProjects").Select(e => e.Value).SingleOrDefault()
        ?? throw new InvalidOperationException("build/TestTierGuard.targets holds no OrmLiteLegacyTestProjects property");
    return value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

IEnumerable<string> TierProjectsOf(string tierFolder)
{
    var root = Root();
    var folder = Path.Combine(root, tierFolder);
    if (!Directory.Exists(folder)) return [];
    return Directory.EnumerateFiles(folder, "*.csproj", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
        .Where(f => !f.Split('/').Any(x => x is "bin" or "obj")).Order(StringComparer.Ordinal);
}

string Root()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
    throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
}

// runs msbuild with the guard target only (no compile), returns the exit code and the output
(int Exit, string Output) Msbuild(string project, params string[] extra)
{
    var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var a in new[] { "msbuild", project, "-nologo", "-nodeReuse:false", "-v:m", "-t:" + Target }.Concat(extra))
        info.ArgumentList.Add(a);
    info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
    using var p = Process.Start(info)!;
    var err = p.StandardError.ReadToEndAsync();
    var output = p.StandardOutput.ReadToEnd() + err.Result;
    p.WaitForExit();
    return (p.ExitCode, output);
}

// ---- self-test ----

void Put(string root, string relative, string text)
{
    var path = Path.Combine(root, relative);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, text);
}

void Plant(string root, string folder, bool isTest) =>
    Put(root, folder + "/" + Path.GetFileName(folder) + ".csproj",
        string.Format(Stub, isTest ? "<IsTestProject>true</IsTestProject>" : ""));

// a throwaway root that holds the real root Directory.Build.targets and the real build/ folder, so the real import
// line and the real target are what is exercised; the projects in it are empty stubs
string NewRoot(string real, bool withPorts)
{
    var root = Path.Combine(Path.GetTempPath(), "tierroot-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    File.Copy(Path.Combine(real, "Directory.Build.targets"), Path.Combine(root, "Directory.Build.targets"));
    Directory.CreateDirectory(Path.Combine(root, "build"));
    foreach (var f in Directory.GetFiles(Path.Combine(real, "build")))
        File.Copy(f, Path.Combine(root, "build", Path.GetFileName(f)));
    Plant(root, "tests/Unit/Neemle.OrmLite.Tests.Unit", true);
    Plant(root, "tests/Integration/Neemle.OrmLite.Tests.Integration", true);
    Plant(root, "tests/Tests", true);
    if (withPorts) Plant(root, "tests/Ports.Tests", true);
    return root;
}

int SelfTest()
{
    var real = Root();
    var failures = new List<string>();
    var roots = new List<string>();
    var before = Directory.GetFileSystemEntries(real, "*", SearchOption.TopDirectoryOnly).Length;
    try
    {
        var full = NewRoot(real, true);
        roots.Add(full);
        // passing: the two tier projects and both legacy projects, and a non-test project outside the tiers
        Plant(full, "demo/NotATest", false);
        foreach (var ok in new[] { "tests/Unit/Neemle.OrmLite.Tests.Unit", "tests/Integration/Neemle.OrmLite.Tests.Integration",
                     "tests/Tests", "tests/Ports.Tests", "demo/NotATest" })
            Expect(full, ok, true, null, "accepted: " + ok);
        // refused: a test project outside both roots, under tests/, demo/ and examples/ (and a deeper tests/ folder)
        foreach (var bad in new[] { "tests/Planted", "demo/Planted", "examples/Planted", "tests/Other/Planted",
                     "tests/UnitX/Planted" })
        {
            Plant(full, bad, true);
            Expect(full, bad, false, "outside the two tier roots tests/Unit/ and tests/Integration/", "refused: " + bad);
        }
        // a project in a tier is accepted at any depth below the root
        Plant(full, "tests/Unit/Deeper/Sub/Sub", true);
        Expect(full, "tests/Unit/Deeper/Sub/Sub", true, null, "accepted: tests/Unit/Deeper/Sub");
        // the stale legacy entry: tests/Ports.Tests has no project, so every test project fails, naming the entry
        var stale = NewRoot(real, false);
        roots.Add(stale);
        Expect(stale, "tests/Unit/Neemle.OrmLite.Tests.Unit", false, "tests/Ports.Tests/Ports.Tests.csproj of the closed set",
            "refused: a legacy entry without a project");
        // the root file really imports the guard, and the target is keyed on IsTestProject
        var targets = File.ReadAllText(Path.Combine(real, "Directory.Build.targets"));
        if (!targets.Contains("<Import Project=\"build/TestTierGuard.targets\" />", StringComparison.Ordinal))
            failures.Add("the root Directory.Build.targets does not import build/TestTierGuard.targets");
        if (!File.ReadAllText(Path.Combine(real, "build/TestTierGuard.targets")).Contains("Condition=\"'$(IsTestProject)' == 'true'\"", StringComparison.Ordinal))
            failures.Add("build/TestTierGuard.targets is not keyed on IsTestProject");
        if (File.Exists(Path.Combine(real, "tests/Directory.Build.targets")))
            failures.Add("tests/Directory.Build.targets exists: it would stop the root targets applying under tests/");
    }
    finally
    {
        foreach (var r in roots) Directory.Delete(r, true);
    }
    // the scan of the other projects sees a test framework without the SDK (an xunit.v3 project), and a plain library passes
    foreach (var framework in new[] { "<PackageReference Include=\"xunit.v3\" />", "<PackageReference Include=\"xunit.v3.mtp-v2\" />", "<PackageReference Include=\"NUnit\" />",
                 "<PackageReference Include=\"MSTest.TestFramework\" />", "<PackageReference Include=\"Microsoft.NET.Test.Sdk\" />" })
        if (!NamesATestProject("<Project>" + framework + "</Project>")) failures.Add("the scan does not see " + framework);
    if (NamesATestProject("<Project><PackageReference Include=\"Npgsql\" /></Project>")) failures.Add("the scan refuses a plain library");
    if (Directory.GetFileSystemEntries(real, "*", SearchOption.TopDirectoryOnly).Length != before)
        failures.Add("the self-test changed the top level of the repository");
    foreach (var f in failures) Console.Error.WriteLine("SELF-TEST FAIL: " + f);
    Console.WriteLine("self-test: " + (failures.Count == 0 ? "all cases hold" : failures.Count + " failed"));
    return failures.Count == 0 ? 0 : 1;

    void Expect(string root, string folder, bool pass, string? text, string name)
    {
        var (exit, output) = Msbuild(Path.Combine(root, folder, Path.GetFileName(folder) + ".csproj"));
        var ok = pass ? exit == 0 && !output.Contains("ORMTIER", StringComparison.Ordinal)
            : exit != 0 && output.Contains("ORMTIER", StringComparison.Ordinal) && output.Contains(text!, StringComparison.Ordinal);
        if (!ok) failures.Add($"{name}: exit {exit}, expected {(pass ? "pass" : "fail with `" + text + "`")}, output: {output.Trim()}");
    }
}

// ---- check ----

bool NamesATestProject(string text) =>
    text.Contains("Microsoft.NET.Test.Sdk", StringComparison.Ordinal) || text.Contains("IsTestProject", StringComparison.Ordinal)
    || System.Text.RegularExpressions.Regex.IsMatch(text, "Include\\s*=\\s*\"(xunit|nunit|mstest)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

int Check()
{
    var root = Root();
    var failures = new List<string>();
    foreach (var tier in TierFolders)
        if (!TierProjectsOf(tier).Any()) failures.Add("the tier folder " + tier + " holds no test project");
    foreach (var project in TierProjects.Concat(LegacyProjects))
    {
        var path = Path.Combine(root, project);
        if (!File.Exists(path)) { failures.Add("the test project " + project + " does not exist"); continue; }
        // -restore so that Microsoft.NET.Test.Sdk is resolved and IsTestProject is really true for this project
        var (exit, output) = Msbuild(path, "-restore", "-getProperty:IsTestProject");
        if (exit != 0) failures.Add(project + " is refused by the guard: " + output.Trim());
        else if (output.Trim() != "true")
            failures.Add(project + " is not a test project (IsTestProject is not true), so the guard says nothing about it: " + output.Trim());
    }
    var known = TierProjects.Concat(LegacyProjects).Select(p => Path.GetFullPath(Path.Combine(root, p))).ToHashSet();
    foreach (var file in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
        if (known.Contains(file) || relative.Split('/').Any(s => s is "bin" or "obj" or ".git" or ".tools" or "artifacts")) continue;
        var text = File.ReadAllText(file);
        // a test framework reference counts as much as the SDK: an xunit.v3 project needs no Microsoft.NET.Test.Sdk, so the
        // guard target (keyed on IsTestProject) would never see it
        if (NamesATestProject(text))
            failures.Add(relative + " names Microsoft.NET.Test.Sdk, IsTestProject or a test framework but is not one of the tier or legacy test projects");
    }
    foreach (var f in failures) Console.Error.WriteLine("FAIL: " + f);
    if (failures.Count == 0) Console.WriteLine("PASS: the tier and legacy test projects pass the structure guard and no other project is a test project.");
    return failures.Count == 0 ? 0 : 1;
}
