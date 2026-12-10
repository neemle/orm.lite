#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
// One case of the equality rule: its name, whether it must be accepted, and the pairs (source, packed) of the
// targets and of the props.
using AssetCase = (string Name, bool Clean,
    (string Source, string Packed) Targets, (string Source, string Packed) Props);

if (args.Length < 1)
{
    Console.Error.WriteLine("usage: PackCheck.cs package <artifacts folder | core nupkg> | demo-guard | demo-guard-self-test");
    return 2;
}

var root = FindRoot();

switch (args[0])
{
    case "package" when args.Length == 2:
        return PackageChecks(Path.GetFullPath(args[1]));
    case "demo-guard":
        return DemoGuard(Path.Combine(root, "demo"), "[$(OrmLiteVersion)]", Console.Out, Console.Error) ? 0 : 1;
    case "demo-guard-self-test":
        return DemoGuardSelfTest();
    default:
        Console.Error.WriteLine("unknown command or arguments: " + string.Join(' ', args));
        return 2;
}

string FindRoot()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
    throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
}

string RootVersion()
{
    var start = new ProcessStartInfo("dotnet")
    {
        WorkingDirectory = root,
        UseShellExecute = false,
        RedirectStandardOutput = true,
    };
    foreach (var argument in new[] { "msbuild", "src/Core/Core.csproj", "-nologo", "-t:ResolveOrmLiteVersion", "-getProperty:OrmLiteVersion" })
        start.ArgumentList.Add(argument);
    using var process = Process.Start(start)!;
    var version = process.StandardOutput.ReadToEnd().Trim();
    process.WaitForExit();
    if (process.ExitCode != 0 || version.Length == 0)
        throw new InvalidOperationException("Could not resolve the project version: " + version);
    return version;
}

bool LeavesTheDemo(string project) =>
    project.Contains("..", StringComparison.Ordinal)
    || Path.IsPathRooted(project)
    || (project.StartsWith("$(", StringComparison.Ordinal) && !project.StartsWith("$(MSBuildThisFileDirectory)", StringComparison.Ordinal));

// The generator and core projects take this one property, so it is the version the generator builds against.
string ComposerVersion()
{
    var props = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
    return props.Descendants().Single(e => e.Name.LocalName == "OrmLiteComposerVersion").Value.Trim();
}

// The built-in JSON codec's version, written once next to the Composer one (ORML-309).
string JsonLiteVersion()
{
    var props = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
    return props.Descendants().Single(e => e.Name.LocalName == "OrmLiteJsonLiteVersion").Value.Trim();
}

// The attribute the generator reads a [JsonColumn] property by: the one name the packed targets register as a JsonLite root.
string JsonColumnAttributeName()
{
    var text = File.ReadAllText(Path.Combine(root, "src", "Generator", "JsonCodecBinding.cs"));
    return Regex.Match(text, "AttributeName = \"(?<name>[^\"]+)\"").Groups["name"].Value;
}

// The dependency rules of the three packages. The core depends on exactly two packages: the code generation library, whose
// build assets must NOT flow to a consumer (it is a compile-time dependency of the generator), and the JSON codec, whose
// generator and build assets MUST flow (no exclude of any asset), because the consumer's [JsonColumn] types get their codecs
// from JsonLite's own generator. A provider package declares neither; they reach it through the core.
static List<string> DependencyIssues(XDocument core, XDocument postgres, XDocument sqlite, string composerVersion, string jsonLiteVersion)
{
    var issues = new List<string>();
    static string Id(XElement d) => d.Attribute("id")?.Value ?? "";
    static bool Named(XElement d, string name) => string.Equals(Id(d), name, StringComparison.OrdinalIgnoreCase);
    static List<XElement> Dependencies(XElement scope) => scope.Descendants().Where(e => e.Name.LocalName == "dependency").ToList();
    static string[] Split(string? value) => (value ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    // Package ids are case-insensitive. A nuspec may hold one dependency group per target framework, and each group is what a
    // consumer of that framework restores, so every group must satisfy the rules by itself.
    var groups = core.Descendants().Where(e => e.Name.LocalName == "group").ToList();
    if (groups.Count == 0) groups.Add(core.Root!);
    foreach (var group in groups)
    {
        var where = groups.Count > 1 ? " (group " + (group.Attribute("targetFramework")?.Value ?? "without a target framework") + ")" : "";
        var dependencies = Dependencies(group);
        var composer = dependencies.Where(d => Named(d, "Neemle.CSharpComposer")).ToList();
        if (composer.Count != 1)
            issues.Add("the Neemle.OrmLite nuspec must declare exactly one dependency on Neemle.CSharpComposer, found " + composer.Count + where);
        else
        {
            if (composer[0].Attribute("version")?.Value != composerVersion)
                issues.Add("the Neemle.OrmLite nuspec depends on Neemle.CSharpComposer " + composer[0].Attribute("version")?.Value + ", but the generator project builds against " + composerVersion + where);
            var excluded = Split(composer[0].Attribute("exclude")?.Value);
            foreach (var asset in new[] { "Build", "Analyzers" })
                if (!excluded.Contains(asset, StringComparer.OrdinalIgnoreCase))
                    issues.Add("the Neemle.CSharpComposer dependency does not exclude the " + asset + " assets, so they would flow to every consumer" + where);
        }
        var jsonLite = dependencies.Where(d => Named(d, "Neemle.JsonLite")).ToList();
        if (jsonLite.Count != 1)
            issues.Add("the Neemle.OrmLite nuspec must declare exactly one dependency on Neemle.JsonLite, found " + jsonLite.Count + where);
        else
        {
            if (jsonLite[0].Attribute("version")?.Value != jsonLiteVersion)
                issues.Add("the Neemle.OrmLite nuspec depends on Neemle.JsonLite " + jsonLite[0].Attribute("version")?.Value + ", but Directory.Build.props names " + jsonLiteVersion + where);
            if (Split(jsonLite[0].Attribute("exclude")?.Value).Length != 0)
                issues.Add("the Neemle.JsonLite dependency excludes assets (" + jsonLite[0].Attribute("exclude")!.Value + "), so its generator and build assets would not reach a consumer" + where);
            var include = Split(jsonLite[0].Attribute("include")?.Value);
            if (include.Length != 0 && !include.Contains("All", StringComparer.OrdinalIgnoreCase))
                issues.Add("the Neemle.JsonLite dependency includes only " + jsonLite[0].Attribute("include")!.Value + ", so its generator and build assets would not reach a consumer" + where);
        }
        foreach (var other in dependencies.Where(d => !Named(d, "Neemle.CSharpComposer") && !Named(d, "Neemle.JsonLite")))
            issues.Add("the Neemle.OrmLite nuspec declares an unexpected dependency on " + Id(other) + where);
    }
    foreach (var (id, spec) in new[] { ("Neemle.OrmLite.Postgres", postgres), ("Neemle.OrmLite.Sqlite", sqlite) })
        foreach (var name in new[] { "Neemle.CSharpComposer", "Neemle.JsonLite" })
            if (Dependencies(spec.Root!).Any(d => Named(d, name)))
                issues.Add(id + " declares " + name + " itself; it reaches the provider package through the core package");
    return issues;
}

// Each dependency rule must refuse its own violation: a rule that cannot fail would let the dependency block rot.
int DependencyRulesSelfTest()
{
    var failed = false;
    const string composerVersion = "1.2.3";
    const string jsonLiteVersion = "4.5.6";
    static XDocument Spec(params string[] dependencies) => XDocument.Parse(
        "<package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata><dependencies><group targetFramework=\"net10.0\">"
        + string.Concat(dependencies) + "</group></dependencies></metadata></package>");
    const string Composer = "<dependency id=\"Neemle.CSharpComposer\" version=\"1.2.3\" exclude=\"Build,Analyzers\" />";
    const string JsonLite = "<dependency id=\"Neemle.JsonLite\" version=\"4.5.6\" include=\"All\" />";
    var provider = Spec("<dependency id=\"Neemle.OrmLite\" version=\"[9.9.9]\" />");

    void Case(string name, bool expectedClean, XDocument core, XDocument? postgres = null, XDocument? sqlite = null)
    {
        var issues = DependencyIssues(core, postgres ?? provider, sqlite ?? provider, composerVersion, jsonLiteVersion);
        var ok = (issues.Count == 0) == expectedClean;
        Console.WriteLine((ok ? "ok   " : "FAIL ") + "dependency case " + name + ": expected " + (expectedClean ? "clean" : "refused") + ", got " + (issues.Count == 0 ? "clean" : "refused"));
        if (!ok) failed = true;
    }

    Case("both-dependencies", true, Spec(Composer, JsonLite));
    Case("json-lite-without-include", true, Spec(Composer, "<dependency id=\"Neemle.JsonLite\" version=\"4.5.6\" />"));
    Case("json-lite-missing", false, Spec(Composer));
    Case("json-lite-twice", false, Spec(Composer, JsonLite, JsonLite));
    Case("json-lite-wrong-version", false, Spec(Composer, "<dependency id=\"Neemle.JsonLite\" version=\"4.5.7\" include=\"All\" />"));
    Case("json-lite-bracketed-range", false, Spec(Composer, "<dependency id=\"Neemle.JsonLite\" version=\"[4.5.6,5.0.0)\" include=\"All\" />"));
    Case("json-lite-exact-pin", false, Spec(Composer, "<dependency id=\"Neemle.JsonLite\" version=\"[4.5.6]\" include=\"All\" />"));
    Case("json-lite-analyzers-excluded", false, Spec(Composer, "<dependency id=\"Neemle.JsonLite\" version=\"4.5.6\" exclude=\"Build,Analyzers\" />"));
    Case("json-lite-build-excluded", false, Spec(Composer, "<dependency id=\"Neemle.JsonLite\" version=\"4.5.6\" exclude=\"Build\" include=\"All\" />"));
    Case("json-lite-runtime-only", false, Spec(Composer, "<dependency id=\"Neemle.JsonLite\" version=\"4.5.6\" include=\"Compile,Runtime\" />"));
    Case("composer-missing", false, Spec(JsonLite));
    Case("composer-wrong-version", false, Spec("<dependency id=\"Neemle.CSharpComposer\" version=\"1.2.4\" exclude=\"Build,Analyzers\" />", JsonLite));
    Case("composer-assets-flow", false, Spec("<dependency id=\"Neemle.CSharpComposer\" version=\"1.2.3\" />", JsonLite));
    Case("extra-dependency", false, Spec(Composer, JsonLite, "<dependency id=\"Other.Package\" version=\"1.0.0\" />"));
    Case("provider-declares-json-lite", false, Spec(Composer, JsonLite), Spec("<dependency id=\"Neemle.OrmLite\" version=\"[9.9.9]\" />", JsonLite));
    Case("provider-declares-composer", false, Spec(Composer, JsonLite), null, Spec("<dependency id=\"Neemle.OrmLite\" version=\"[9.9.9]\" />", Composer));

    // Package ids are case-insensitive, and a nuspec may hold several dependency groups: a rule that reads ids ordinally, or reads
    // every group as one, can be walked around (ORML-397 hygiene).
    Case("provider-declares-json-lite-other-case", false, Spec(Composer, JsonLite),
        Spec("<dependency id=\"Neemle.OrmLite\" version=\"[9.9.9]\" />", "<dependency id=\"neemle.jsonlite\" version=\"4.5.6\" />"));
    Case("core-ids-in-other-case", true, Spec("<dependency id=\"neemle.csharpcomposer\" version=\"1.2.3\" exclude=\"Build,Analyzers\" />",
        "<dependency id=\"NEEMLE.JSONLITE\" version=\"4.5.6\" include=\"All\" />"));
    var twoGroups = XDocument.Parse("<package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata><dependencies>"
        + "<group targetFramework=\"net10.0\">" + Composer + "</group>"
        + "<group targetFramework=\"netstandard2.0\">" + JsonLite + "</group>"
        + "</dependencies></metadata></package>");
    Case("json-lite-only-in-another-group", false, twoGroups);
    var twoGoodGroups = XDocument.Parse("<package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata><dependencies>"
        + "<group targetFramework=\"net10.0\">" + Composer + JsonLite + "</group>"
        + "<group targetFramework=\"net11.0\">" + Composer + JsonLite + "</group>"
        + "</dependencies></metadata></package>");
    Case("both-dependencies-in-every-group", true, twoGoodGroups);

    Console.WriteLine(failed ? "FAIL: the dependency rules do not hold their own cases" : "PASS: the dependency rules refuse every violation they are meant to refuse.");
    return failed ? 1 : 0;
}

// The pack copies the two build assets of src/Core/assets into buildTransitive verbatim (Core.csproj,
// OrmLitePackContent), so a packed asset must equal its source file in every byte. A check for a list of substrings
// is satisfied by a file that differs (a comment can hold them all); equality cannot be. Both texts are the raw bytes
// read as Latin-1, one char per byte. The packed targets must also name the attribute the generator reads a
// [JsonColumn] property by, and neither packed asset may mention the retired OrmLiteJsonCodec property. The
// behavioural check of the root list is the P1 to P4 consumers.
static List<string> BuildAssetIssues(
    string sourceTargets, string packedTargets, string sourceProps, string packedProps, string attributeName)
{
    var issues = new List<string>();
    if (!string.Equals(sourceTargets, packedTargets, StringComparison.Ordinal))
        issues.Add("the packed Neemle.OrmLite.targets differs from src/Core/assets/Neemle.OrmLite.targets");
    if (!string.Equals(sourceProps, packedProps, StringComparison.Ordinal))
        issues.Add("the packed Neemle.OrmLite.props differs from src/Core/assets/Neemle.OrmLite.props");
    if (!packedTargets.Contains(attributeName, StringComparison.Ordinal))
        issues.Add("the packed Neemle.OrmLite.targets does not name " + attributeName + " (the JsonColumn root)");
    if (packedTargets.Contains("OrmLiteJsonCodec", StringComparison.Ordinal)
        || packedProps.Contains("OrmLiteJsonCodec", StringComparison.Ordinal))
        issues.Add("the packed build assets still mention the retired OrmLiteJsonCodec property");
    return issues;
}

static (string Source, string Packed) Same(string text) => (text, text);

// The cases that change the targets in the pack, or in the source and the pack alike.
static List<AssetCase> TargetsCases(string targets, string props)
{
    var t = Same(targets);
    var p = Same(props);
    const string oldSubstrings = "OrmLiteRegisterJsonLiteRoot TreatAsLocalProperty=\"JsonLiteRootAttributes\" "
        + "GenerateMSBuildEditorConfigFileCore [\\s;,]+ Distinct() ";
    var retired = targets.Replace("</Target>", "<!-- OrmLiteJsonCodec --></Target>", StringComparison.Ordinal);
    (string Source, string Packed) Packed(string text) => (targets, text);
    return
    [
        ("identical", true, t, p),
        ("one-byte-different", false, Packed(targets.Replace("</Target>", " </Target>", StringComparison.Ordinal)), p),
        ("old-substrings-kept-in-a-comment", false,
            Packed(targets.Replace("<!--", "<!-- " + oldSubstrings, StringComparison.Ordinal)), p),
        ("attribute-not-named", false, Same(targets.Replace("Ns.MarkAttribute", "Other", StringComparison.Ordinal)), p),
        ("retired-property-mentioned", false, Same(retired), p),
        ("case-only-different", false, Packed(targets.Replace("Register", "register", StringComparison.Ordinal)), p),
        ("same-length-one-character", false,
            Packed(targets.Replace("Project", "Projecx", StringComparison.Ordinal)), p),
        ("trailing-newline-missing", false, Packed(targets.TrimEnd('\n')), p),
        ("crlf-line-endings", false, Packed(targets.Replace("\n", "\r\n", StringComparison.Ordinal)), p),
        ("byte-order-mark-prefixed", false, Packed("\u00EF\u00BB\u00BF" + targets), p),
    ];
}

// The cases that change the props in the pack, or give the source props a text of their own.
static List<AssetCase> PropsCases(string targets, string props)
{
    var t = Same(targets);
    const string other = "<Project><!-- another props --></Project>\n";
    var retired = props.Replace("<Project />", "<Project><!--OrmLiteJsonCodec--></Project>", StringComparison.Ordinal);
    (string Source, string Packed) Packed(string text) => (props, text);
    return
    [
        ("props-different", false, t, Packed("<Project> </Project>\n")),
        ("retired-property-in-props-only", false, t, Same(retired)),
        ("props-trailing-newline-missing", false, t, Packed(props.TrimEnd('\n'))),
        ("props-case-only-different", false, t,
            Packed(props.Replace("<Project />", "<project />", StringComparison.Ordinal))),
        ("props-equal-and-not-the-default", true, t, Same(other)),
    ];
}

// The equality rule must refuse its own violations, and the case that made the old substring list worthless is one of
// them: a targets text that differs from its source but still carries every substring that list looked for (ORML-397).
int BuildAssetRulesSelfTest()
{
    var failed = false;
    const string targets =
        "<Project><Target Name=\"OrmLiteRegisterJsonLiteRoot\"><!-- Ns.MarkAttribute --></Target></Project>\n";
    const string props = "<Project />\n";
    foreach (var (name, clean, t, p) in TargetsCases(targets, props).Concat(PropsCases(targets, props)))
    {
        var issues = BuildAssetIssues(t.Source, t.Packed, p.Source, p.Packed, "Ns.MarkAttribute");
        var ok = (issues.Count == 0) == clean;
        Console.WriteLine((ok ? "ok   " : "FAIL ") + "build asset case " + name + ": expected "
            + (clean ? "clean" : "refused") + ", got " + (issues.Count == 0 ? "clean" : "refused"));
        if (!ok) failed = true;
    }

    Console.WriteLine(failed
        ? "FAIL: the build asset rules do not hold their own cases"
        : "PASS: the build asset rules refuse every violation they are meant to refuse.");
    return failed ? 1 : 0;
}

// The README rules live in scripts/ReadmeCheck.cs (a file-based app is one file); its output is this process's own.
int RunReadmeGuard(string artifacts, string version)
{
    var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false };
    foreach (var argument in new[] { "run", Path.Combine("scripts", "ReadmeCheck.cs"), "--", "all", artifacts, version })
        start.ArgumentList.Add(argument);
    using var guard = Process.Start(start)!;
    guard.WaitForExit();
    return guard.ExitCode;
}

// The version stamps of the packed assemblies are read by scripts/PackVersions.cs, in the same way.
int RunVersionGuard(string artifacts, string version)
{
    var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false };
    var script = Path.Combine("scripts", "PackVersions.cs");
    foreach (var argument in new[] { "run", script, "--", "check", artifacts, version })
        start.ArgumentList.Add(argument);
    using var guard = Process.Start(start)!;
    guard.WaitForExit();
    return guard.ExitCode;
}

bool DemoGuard(string demo, string version, TextWriter output, TextWriter errors)
{
    var bad = false;
    void Fail(string message)
    {
        errors.WriteLine("FAIL: " + message);
        bad = true;
    }

    var files = Directory.EnumerateFiles(demo, "*", SearchOption.AllDirectories)
        .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".demo-packages"))
        .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            || f.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
            || f.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
        .ToList();
    foreach (var stray in StrayConfigs(demo))
        Fail("the demo must not carry its own " + stray + ": it would change where the packages or the SDK come from");
    var packages = new List<(string Id, string? Version)>();
    foreach (var file in files)
    {
        var name = Path.GetRelativePath(demo, file);
        XDocument document;
        try
        {
            document = XDocument.Load(file);
        }
        catch (Exception error)
        {
            Fail("the demo build file " + name + " cannot be read as XML: " + error.Message);
            continue;
        }

        foreach (var element in document.Descendants())
        {
            var local = element.Name.LocalName;
            if (string.Equals(local, "ProjectReference", StringComparison.OrdinalIgnoreCase))
                Fail("the demo must reference packages, not a project: " + name + " has a ProjectReference");
            else if (string.Equals(local, "Reference", StringComparison.OrdinalIgnoreCase) || string.Equals(local, "HintPath", StringComparison.OrdinalIgnoreCase))
                Fail("the demo must reference packages, not an assembly: " + name + " has a " + local);
            else if (string.Equals(local, "Import", StringComparison.OrdinalIgnoreCase)
                && LeavesTheDemo(element.Attribute("Project")?.Value ?? "")
                && !(name == "Directory.Build.targets"
                    && element.Attribute("Project")?.Value == "$(MSBuildThisFileDirectory)../Directory.Build.targets"))
                Fail("the demo must not import build files from outside the demo: " + name);
            else if (string.Equals(local, "PackageReference", StringComparison.OrdinalIgnoreCase))
                packages.Add((element.Attribute("Include")?.Value ?? element.Attribute("Update")?.Value ?? "", element.Attribute("Version")?.Value));
        }
    }

    var library = packages.Where(p => p.Id.StartsWith("Neemle.OrmLite", StringComparison.Ordinal)).ToList();
    if (!library.Any(p => p.Id == "Neemle.OrmLite"))
        Fail("the demo does not reference the Neemle.OrmLite package");
    if (!library.Any(p => p.Id is "Neemle.OrmLite.Postgres" or "Neemle.OrmLite.Sqlite"))
        Fail("the demo references no provider package (Neemle.OrmLite.Postgres or Neemle.OrmLite.Sqlite)");
    foreach (var (id, referenced) in library.Where(p => p.Version != version))
        Fail("the demo references " + id + " " + (referenced ?? "without a version") + ", not the packed version " + version);

    if (!bad) output.WriteLine("PASS: the demo consumes the packages at the packed version, and no project or assembly.");
    return !bad;
}

int DemoGuardSelfTest()
{
    var failed = false;
    var work = Path.Combine(Path.GetTempPath(), "orm-lite-guard-" + Guid.NewGuid().ToString("N"));
    const string Version = "9.9.9-test";
    try
    {
        string Csproj(string items) => "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>" + items + "</ItemGroup></Project>";
        const string Core = "<PackageReference Include=\"Neemle.OrmLite\" Version=\"" + Version + "\" />";
        const string Sqlite = "<PackageReference Include=\"Neemle.OrmLite.Sqlite\" Version=\"" + Version + "\" />";

        void Case(string name, bool expected, string csproj, string? extraName = null, string? extra = null)
        {
            var dir = Path.Combine(work, name);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "OrmLiteDemo.csproj"), csproj);
            if (extraName is not null) File.WriteAllText(Path.Combine(dir, extraName), extra!);
            var got = DemoGuard(dir, Version, TextWriter.Null, TextWriter.Null);
            Console.WriteLine((got == expected ? "ok   " : "FAIL ") + "guard case " + name + ": expected " + (expected ? "pass" : "refuse") + ", got " + (got ? "pass" : "refuse"));
            if (got != expected) failed = true;
        }

        Case("packages-only", true, Csproj(Core + Sqlite));
        Case("project-reference", false, Csproj(Core + Sqlite + "<ProjectReference Include=\"../src/Runtime/Runtime.csproj\" />"));
        Case("project-reference-lowercase", false, Csproj(Core + Sqlite + "<projectreference Include=\"../src/X/X.csproj\" />"));
        Case("project-reference-in-targets", false, Csproj(Core + Sqlite), "Directory.Build.targets",
            "<Project><ItemGroup><ProjectReference Include=\"../src/X/X.csproj\" /></ItemGroup></Project>");
        Case("assembly-reference", false, Csproj(Core + Sqlite + "<Reference Include=\"X\"><HintPath>../src/X/bin/X.dll</HintPath></Reference>"));
        Case("import-from-outside", false, Csproj(Core + Sqlite), "Directory.Build.props", "<Project><Import Project=\"../Directory.Build.props\" /></Project>");
        Case("import-absolute-path", false, Csproj(Core + Sqlite), "Directory.Build.props", "<Project><Import Project=\"/elsewhere/x.props\" /></Project>");
        Case("import-from-property", false, Csproj(Core + Sqlite), "Directory.Build.props", "<Project><Import Project=\"$(SomeRoot)x.props\" /></Project>");
        Case("import-beside-the-file", true, Csproj(Core + Sqlite), "Directory.Build.props", "<Project><Import Project=\"$(MSBuildThisFileDirectory)x.props\" /></Project>");
        Case("no-core", false, Csproj(Sqlite));
        Case("no-provider", false, Csproj(Core));
        Case("other-version", false, Csproj(Core + "<PackageReference Include=\"Neemle.OrmLite.Sqlite\" Version=\"0.0.1\" />"));
        Case("no-version", false, Csproj(Core + "<PackageReference Include=\"Neemle.OrmLite.Sqlite\" />"));
        Case("not-xml", false, "this is not a project");
        Case("nuget-config-in-demo", false, Csproj(Core + Sqlite), "nuget.config", "<configuration />");
        Case("nuget-config-other-case", false, Csproj(Core + Sqlite), "NuGet.Config", "<configuration />");
        Case("global-json-in-demo", false, Csproj(Core + Sqlite), "global.json", "{}");
    }
    finally
    {
        try { Directory.Delete(work, recursive: true); } catch (IOException) { }
    }

    Console.WriteLine(failed ? "FAIL: the demo guard does not hold its own cases" : "PASS: the demo guard refuses every bypass it is meant to refuse.");
    return failed ? 1 : 0;
}

int PackageChecks(string location)
{
    if (DependencyRulesSelfTest() != 0) return 1;
    if (BuildAssetRulesSelfTest() != 0) return 1;
    var failed = false;
    string? HeldForOrml396 = "HELD for ORML-396: consumer B still loads Neemle.JsonLite's generator (architecture decision D4)";
    void Fail(string message)
    {
        Console.Error.WriteLine("FAIL: " + message);
        failed = true;
    }

    var folder = Directory.Exists(location) ? location : Path.GetDirectoryName(location)!;
    var rootVersion = RootVersion();
    var packages = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var id in new[] { "Neemle.OrmLite", "Neemle.OrmLite.Postgres", "Neemle.OrmLite.Sqlite" })
    {
        var expected = Path.Combine(folder, id + "." + rootVersion + ".nupkg");
        if (!File.Exists(expected))
            Fail("expected package " + expected);
        else
            packages[id] = expected;
    }
    if (failed) return 1;

    var specs = packages.ToDictionary(p => p.Key, p => XDocument.Parse(ReadNuspec(p.Value)), StringComparer.Ordinal);
    string Meta(string id, string name) => specs[id].Descendants().FirstOrDefault(e => e.Name.LocalName == name && e.Parent?.Name.LocalName == "metadata")?.Value.Trim() ?? "";
    var version = Meta("Neemle.OrmLite", "version");
    if (version != rootVersion) Fail("the core package is version " + version + " but Git resolves " + rootVersion);
    foreach (var id in packages.Keys)
    {
        if (Meta(id, "id") != id) Fail(id + ": the nuspec id is " + Meta(id, "id"));
        if (Meta(id, "version") != version) Fail(id + ": version " + Meta(id, "version") + " differs from the core package version " + version);
        if (!Path.GetFileName(packages[id]).Equals(id + "." + Meta(id, "version") + ".nupkg", StringComparison.Ordinal))
            Fail(id + ": the file name " + Path.GetFileName(packages[id]) + " does not carry the nuspec version");
        foreach (var field in new[] { "authors", "description", "readme", "projectUrl", "tags", "copyright", "icon",
            "releaseNotes" })
            if (Meta(id, field).Length == 0) Fail(id + ": the nuspec has no " + field);
        var repository = specs[id].Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "repository" && e.Parent?.Name.LocalName == "metadata");
        if (repository?.Attribute("url")?.Value != "https://github.com/neemle/orm.lite")
            Fail(id + ": the nuspec repository url is " + (repository?.Attribute("url")?.Value ?? "missing"));
        var license = specs[id].Descendants().FirstOrDefault(e => e.Name.LocalName == "license" && e.Parent?.Name.LocalName == "metadata");
        if (license?.Attribute("type")?.Value != "expression" || license.Value.Trim() != "MIT")
            Fail(id + ": the nuspec must declare the license as type expression MIT, found " + (license is null ? "none" : license.Attribute("type")?.Value + " " + license.Value.Trim()));
    }

    var entries = packages.ToDictionary(p => p.Key, p => ReadEntryNames(p.Value), StringComparer.Ordinal);
    foreach (var (id, names) in entries)
    {
        Console.WriteLine("== " + id);
        foreach (var name in names) Console.WriteLine(name);
    }

    var required = new Dictionary<string, string[]>
    {
        ["Neemle.OrmLite"] =
        [
            "analyzers/dotnet/cs/Neemle.OrmLite.Generator.dll",
            "lib/net10.0/Neemle.OrmLite.Runtime.dll", "lib/net10.0/Neemle.OrmLite.Sql.dll",
            "buildTransitive/Neemle.OrmLite.props", "buildTransitive/Neemle.OrmLite.targets", "README.md", "LICENSE",
            "icon.png", "lib/net10.0/Neemle.OrmLite.Runtime.xml", "lib/net10.0/Neemle.OrmLite.Sql.xml",
        ],
        ["Neemle.OrmLite.Postgres"] =
        [
            "lib/net10.0/Neemle.OrmLite.Postgres.dll", "buildTransitive/Neemle.OrmLite.Postgres.props",
            "buildTransitive/ormlite.capabilities.postgres.txt", "README.md", "LICENSE",
            "icon.png", "lib/net10.0/Neemle.OrmLite.Postgres.xml",
        ],
        ["Neemle.OrmLite.Sqlite"] =
        [
            "lib/net10.0/Neemle.OrmLite.Sqlite.dll", "buildTransitive/Neemle.OrmLite.Sqlite.props",
            "buildTransitive/ormlite.capabilities.sqlite.txt", "README.md", "LICENSE",
            "icon.png", "lib/net10.0/Neemle.OrmLite.Sqlite.xml",
        ],
    };
    foreach (var (id, names) in required)
        foreach (var name in names)
            if (!entries[id].Contains(name, StringComparer.Ordinal)) Fail(id + " lacks " + name);
    foreach (var id in new[] { "Neemle.OrmLite.Postgres", "Neemle.OrmLite.Sqlite" })
        foreach (var name in entries[id].Where(n => n.Contains("Neemle.OrmLite.Runtime", StringComparison.Ordinal)
            || n.Contains("Neemle.OrmLite.Sql.dll", StringComparison.Ordinal) || n.StartsWith("analyzers/", StringComparison.Ordinal)))
            Fail(id + " carries " + name + ", which belongs to the core package only");
    if (failed) return 1;

    Console.WriteLine("==> the packed README is the consumer README: public links only, no private documentation");
    if (RunReadmeGuard(folder, version) != 0) Fail("scripts/ReadmeCheck.cs refused the packed README or a repository source");
    if (failed) return 1;

    Console.WriteLine("==> every packed assembly carries the package version in all three version stamps");
    if (RunVersionGuard(folder, version) != 0) Fail("scripts/PackVersions.cs refused the version of a packed assembly");
    if (failed) return 1;

    Console.WriteLine("==> the provider packages depend on the core package at exactly its version");
    foreach (var id in new[] { "Neemle.OrmLite.Postgres", "Neemle.OrmLite.Sqlite" })
    {
        var dependencies = specs[id].Descendants().Where(e => e.Name.LocalName == "dependency").ToList();
        var core = dependencies.Where(d => d.Attribute("id")?.Value == "Neemle.OrmLite").ToList();
        if (core.Count != 1)
            Fail(id + " must declare exactly one dependency on Neemle.OrmLite, found " + core.Count);
        else
        {
            if (core[0].Attribute("version")?.Value != "[" + version + "]")
                Fail(id + " depends on Neemle.OrmLite " + core[0].Attribute("version")?.Value + ", not exactly [" + version + "]");
            if (core[0].Attribute("exclude") is not null)
                Fail(id + " excludes assets of its Neemle.OrmLite dependency (" + core[0].Attribute("exclude")!.Value + "), so the generator and the build assets would not flow");
        }
        var driver = id.EndsWith(".Postgres", StringComparison.Ordinal) ? "Npgsql" : "Microsoft.Data.Sqlite";
        if (!dependencies.Any(d => d.Attribute("id")?.Value == driver)) Fail(id + " does not depend on " + driver);
    }
    Console.WriteLine("==> the core package takes Neemle.CSharpComposer and Neemle.JsonLite as package dependencies and bundles no copy of either");
    var composerVersion = ComposerVersion();
    var jsonLiteVersion = JsonLiteVersion();
    foreach (var issue in DependencyIssues(specs["Neemle.OrmLite"], specs["Neemle.OrmLite.Postgres"], specs["Neemle.OrmLite.Sqlite"], composerVersion, jsonLiteVersion))
        Fail(issue);
    var coreAssemblies = entries["Neemle.OrmLite"].Where(n => n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToArray();
    var expectedAssemblies = new[] { "analyzers/dotnet/cs/Neemle.OrmLite.Generator.dll", "lib/net10.0/Neemle.OrmLite.Runtime.dll", "lib/net10.0/Neemle.OrmLite.Sql.dll" };
    foreach (var stray in coreAssemblies.Except(expectedAssemblies, StringComparer.Ordinal))
        Fail("Neemle.OrmLite carries the assembly " + stray + ", which is not one of its own; dependencies are resolved by NuGet, not bundled");
    foreach (var (id, names) in entries)
        foreach (var name in names.Where(n => n.Contains("CSharpComposer", StringComparison.OrdinalIgnoreCase)))
            Fail(id + " carries " + name + "; Neemle.CSharpComposer is a dependency resolved by NuGet, not a bundled file");
    foreach (var (id, names) in entries)
        foreach (var name in names.Where(n => n.Contains("JsonLite", StringComparison.OrdinalIgnoreCase)))
            Fail(id + " carries " + name + "; Neemle.JsonLite is a dependency resolved by NuGet, not a bundled file");
    Console.WriteLine("==> the packed build assets equal src/Core/assets byte for byte, and name the JsonColumn root");
    var attributeName = JsonColumnAttributeName();
    if (attributeName.Length == 0) Fail("src/Generator/JsonCodecBinding.cs holds no AttributeName");
    string Source(string file) =>
        Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(root, "src", "Core", "assets", file)));
    string Packed(string file) => ReadEntryRaw(packages["Neemle.OrmLite"], "buildTransitive/" + file);
    foreach (var issue in BuildAssetIssues(Source("Neemle.OrmLite.targets"), Packed("Neemle.OrmLite.targets"),
        Source("Neemle.OrmLite.props"), Packed("Neemle.OrmLite.props"), attributeName))
        Fail(issue);

    Console.WriteLine("==> each provider package ships its capability manifest and declares its provider to the build");
    foreach (var (id, provider, factory) in new[]
    {
        ("Neemle.OrmLite.Postgres", "postgres", "global::Neemle.OrmLite.Postgres.PostgresProviderFactory"),
        ("Neemle.OrmLite.Sqlite", "sqlite", "global::Neemle.OrmLite.Sqlite.SqliteProviderFactory"),
    })
    {
        var manifest = "ormlite.capabilities." + provider + ".txt";
        var projectFolder = provider == "postgres" ? "Postgres" : "Sqlite";
        var source = File.ReadAllText(Path.Combine(root, "src", projectFolder, "assets", manifest));
        var packed = ReadEntry(packages[id], "buildTransitive/" + manifest);
        if (!string.Equals(source, packed, StringComparison.Ordinal))
            Fail(id + ": the packed " + manifest + " differs from src/" + projectFolder + "/assets/" + manifest);
        var props = XDocument.Parse(ReadEntry(packages[id], "buildTransitive/" + id + ".props"));
        var declared = props.Descendants().Where(e => e.Name.LocalName == "OrmLiteProviderPackage").ToList();
        if (declared.Count != 1
            || declared[0].Attribute("Include")?.Value != id
            || declared[0].Attribute("Provider")?.Value != provider
            || declared[0].Attribute("Factory")?.Value != factory)
            Fail(id + ": its props file must declare exactly the package " + id + " as provider '" + provider + "' with factory " + factory);
        var additional = props.Descendants().Where(e => e.Name.LocalName == "AdditionalFiles").Select(e => e.Attribute("Include")?.Value).ToList();
        if (additional.Count != 1 || additional[0] != "$(MSBuildThisFileDirectory)" + manifest)
            Fail(id + ": its props file must pass " + manifest + " to the compiler as an additional file");
    }
    if (failed) return 1;
    Console.WriteLine("PASS: three packages under one version, the providers pinned to the core, each with its manifest and provider declaration.");

    var work = Path.Combine(Path.GetTempPath(), "orm-lite-pack-" + Guid.NewGuid().ToString("N"));
    var feed = Path.Combine(work, "feed");
    Directory.CreateDirectory(feed);
    foreach (var package in packages.Values) File.Copy(package, Path.Combine(feed, Path.GetFileName(package)));
    var ambient = new[]
        {
            Environment.GetEnvironmentVariable("ORMLITE_PACK_PACKAGES"),
            Environment.GetEnvironmentVariable("NUGET_PACKAGES"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
        }
        .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p));
    var env = new Dictionary<string, string>
    {
        ["NUGET_PACKAGES"] = Path.Combine(work, "packages"),
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
    };
    var probes = Path.Combine(root, "tests", "PackConsumer");

    try
    {
        var composerCache = ambient is null ? null : Path.Combine(ambient, "neemle.csharpcomposer", composerVersion.ToLowerInvariant(), "neemle.csharpcomposer." + composerVersion.ToLowerInvariant() + ".nupkg");
        Console.WriteLine("==> every consumer restores Neemle.CSharpComposer " + composerVersion + " from the package cache, because the core package depends on it and does not carry it");
        if (composerCache is null || !File.Exists(composerCache))
        {
            Fail("the consumers restore Neemle.CSharpComposer " + composerVersion + " from the package cache, and " + (ambient ?? "no package cache")
                + " does not hold it (expected " + (composerCache ?? "neemle.csharpcomposer/" + composerVersion) + "); restore the solution first, or point ORMLITE_PACK_PACKAGES at a cache that does");
            return 1;
        }

        var jsonLiteCache = Path.Combine(ambient!, "neemle.jsonlite", jsonLiteVersion.ToLowerInvariant(), "neemle.jsonlite." + jsonLiteVersion.ToLowerInvariant() + ".nupkg");
        if (!File.Exists(jsonLiteCache))
        {
            Fail("the consumers restore Neemle.JsonLite " + jsonLiteVersion + " from the package cache, and " + ambient
                + " does not hold it (expected " + jsonLiteCache + "); restore the solution first, or point ORMLITE_PACK_PACKAGES at a cache that does");
            return 1;
        }

        Console.WriteLine("==> consumer A: default reference gets the generators and the runtime");
        var a = NewConsumer("a", [Core("")], "Library", "Probe.cs");
        if (!Build(a, "a"))
        {
            Fail("A: the default consumer did not build");
        }
        else
        {
            ExpectGenerated(a, "A", "ProbeNoteOrm");
            if (Find(Path.Combine(a, "gen"), "OrmLite.Migrations.g.cs").Count == 0)
                Fail("A: the default reference did not emit OrmLite.Migrations.g.cs (analyzer unreachable)");
            ExpectComposerAnalyzer(a, "A", true);
        }

        Console.WriteLine("==> consumer B: ExcludeAssets=analyzers gets the runtime and the actor setting initializer and emits nothing");
        var b = NewConsumer("b", [Core("ExcludeAssets=\"analyzers\"")], "Library", "Probe.cs");
        if (!Build(b, "b", "-p:OrmLiteActorSetting=probe.actor"))
        {
            Fail("B: the runtime-only consumer did not build");
        }
        else
        {
            if (Generated(b) != 0) Fail("B: ExcludeAssets=analyzers still emitted generated files");
            ExpectComposerAnalyzer(b, "B", false);
            if (HeldForOrml396 is null) ExpectNoJsonLiteGenerator(b, "B");
            if (Find(Path.Combine(b, "obj"), "OrmLiteActorSetting.g.cs").Count == 0)
                Fail("B: the actor setting initializer did not reach the runtime-only consumer");
        }

        Console.WriteLine("==> consumer C: IncludeAssets=analyzers has no runtime and cannot compile");
        var c = NewConsumer("c", [Core("IncludeAssets=\"analyzers\"")], "Library", "Probe.cs");
        if (Build(c, "c"))
            Fail("C: an analyzer-only reference compiled although the runtime types are missing");
        else if (!Regex.IsMatch(Log("c"), "error CS0(234|246|103)"))
            Fail("C: the analyzer-only consumer failed, but not on a missing runtime type");

        Console.WriteLine("==> consumer D: OrmLiteDefaultTenant reaches the generator from the package");
        var d = NewConsumer("d", [Core("")], "Library", "Probe.cs", "TenantProbe.cs");
        if (!Build(d, "d", "-p:OrmLiteDefaultTenant=OwnerId"))
        {
            Fail("D: the entity with the pinned tenant property did not build");
        }
        else
        {
            ExpectGenerated(d, "D", "ProbeNoteOrm", "ProbeOwnedOrm");
            if (!EntitySources(d, "ProbeOwnedOrm").Any(f =>
                File.ReadAllText(f).Contains("\"owner_id\"", StringComparison.Ordinal)))
                Fail("D: the pinned tenant column owner_id is absent from the emitted ProbeOwnedOrm");
        }
        var d2 = NewConsumer("d2", [Core("")], "Library", "Probe.cs", "TenantProbe.cs");
        if (Build(d2, "d2"))
            Fail("D: the same entity compiled without the property although the default tenant is not OwnerId");
        else if (!Log("d2").Contains("ORMLITE007", StringComparison.Ordinal))
            Fail("D: the unset consumer failed, but not on ORMLITE007");

        Console.WriteLine("==> consumer E: the actor setting initializer travels in buildTransitive and fires without a call");
        var e1 = NewConsumer("e1", [Core("")], "Exe", "Probe.cs", "Program.cs");
        if (!Build(e1, "e1", "-p:OrmLiteActorSetting=probe.actor"))
            Fail("E: the pinned actor consumer did not build");
        else
            ExpectOutput(e1, "probe.actor", "the pinned consumer");
        var e2 = NewConsumer("e2", [Core("")], "Exe", "Probe.cs", "Program.cs");
        if (!Build(e2, "e2"))
            Fail("E: the unpinned actor consumer did not build");
        else
            ExpectOutput(e2, "ormlite.actor", "the unpinned consumer");

        ExpectBadActorSettingsRefused();

        RunJsonColumnConsumers();

        Console.WriteLine("==> consumer G: a project that only references consumer A gets the runtime and the initializer but no generator");
        var g = NewDownstream("g", "a", "ClassLib", "Library");
        File.WriteAllText(Path.Combine(g, "Downstream.cs"),
            "public static class Downstream { public static System.Type Runtime => typeof(Neemle.OrmLite.OrmLiteSettings); }\n");
        if (!Build(g, "g", "-p:OrmLiteActorSetting=probe.actor"))
        {
            Fail("G: the downstream consumer did not build");
        }
        else
        {
            if (Generated(g) != 0) Fail("G: a project that only references a consumer of the package loaded the generators");
            ExpectComposerAnalyzer(g, "G", false);
            if (Find(Path.Combine(g, "obj"), "OrmLiteActorSetting.g.cs").Count == 0)
                Fail("G: the actor setting initializer did not reach a project that never named the package");
        }

        RunPackagingShapeConsumers();

        Console.WriteLine("==> provider consumers need the third-party packages the provider packages depend on");
        if (ambient is null || !Directory.Exists(Path.Combine(ambient, "npgsql")) || !Directory.Exists(Path.Combine(ambient, "microsoft.data.sqlite")))
        {
            Fail("the provider consumers restore Npgsql and Microsoft.Data.Sqlite from the package cache, and "
                + (ambient ?? "no package cache") + " does not hold them; restore the solution first, or point ORMLITE_PACK_PACKAGES at a cache that does");
        }
        else
        {
            RunProviderConsumers();
        }

        void RunProviderConsumers()
        {
            string[] probe = ["Providers/Entities.cs", "Providers/ProviderProbe.cs", "Providers/Program.cs"];
            var sqliteOnly = new[] { Provider("Neemle.OrmLite.Sqlite") };
            var postgresOnly = new[] { Provider("Neemle.OrmLite.Postgres") };

            Console.WriteLine("==> consumer H: referencing only the Sqlite package is enough: generator, registration, default provider list, a working sqlite");
            var h = NewConsumer("h", sqliteOnly, "Exe", probe);
            if (!Build(h, "h"))
            {
                Fail("H: the sqlite-only consumer did not build");
            }
            else
            {
                ExpectGenerated(h, "H", "ProbeGlobalDocOrm");
                ExpectComposerAnalyzer(h, "H", true);
                ExpectRegistration(h, "H", ["SqliteProviderFactory"], ["PostgresProviderFactory"]);
                ExpectProviderList(h, "H", ["sqlite"]);
                var report = ReadReport(h, "H");
                Expect(report, "H", "installed", "sqlite");
                ExpectStarts(report, "H", "sqlite", "ok rows=1 provider=sqlite global=1");
                ExpectStarts(report, "H", "maintenance", "ok checkpoint=Completed vacuum=Completed analyze=ok reindex=ok integrity=Completed rows=1");
                ExpectNotInstalled(report, "H", "postgres", "Neemle.OrmLite.Postgres", "sqlite");
                ExpectUnset(report, "H", "sqlite");
            }

            Console.WriteLine("==> consumer I: referencing only the Postgres package registers postgres and nothing else");
            var i = NewConsumer("i", postgresOnly, "Exe", probe);
            if (!Build(i, "i"))
            {
                Fail("I: the postgres-only consumer did not build");
            }
            else
            {
                ExpectGenerated(i, "I", "ProbeGlobalDocOrm");
                ExpectComposerAnalyzer(i, "I", true);
                ExpectRegistration(i, "I", ["PostgresProviderFactory"], ["SqliteProviderFactory"]);
                ExpectProviderList(i, "I", ["postgres"]);
                var report = ReadReport(i, "I");
                Expect(report, "I", "installed", "postgres");
                ExpectNotInstalled(report, "I", "sqlite", "Neemle.OrmLite.Sqlite", "postgres");
                ExpectStarts(report, "I", "postgres", "NpgsqlException");
                ExpectUnset(report, "I", "postgres");
            }

            Console.WriteLine("==> consumer J: both provider packages register both and the sqlite one still works");
            var j = NewConsumer("j", [.. sqliteOnly, .. postgresOnly], "Exe", probe);
            if (!Build(j, "j"))
            {
                Fail("J: the consumer of both providers did not build");
            }
            else
            {
                ExpectGenerated(j, "J", "ProbeGlobalDocOrm");
                ExpectComposerAnalyzer(j, "J", true);
                ExpectRegistration(j, "J", ["SqliteProviderFactory", "PostgresProviderFactory"], []);
                ExpectProviderList(j, "J", ["postgres", "sqlite"]);
                var report = ReadReport(j, "J");
                Expect(report, "J", "installed", "postgres,sqlite");
                ExpectStarts(report, "J", "sqlite", "ok rows=1 provider=sqlite global=1");
                ExpectStarts(report, "J", "maintenance", "ok checkpoint=Completed vacuum=Completed analyze=ok reindex=ok integrity=Completed rows=1");
                ExpectStarts(report, "J", "postgres", "NpgsqlException");
                ExpectUnset(report, "J", "postgres, sqlite");
            }

            Console.WriteLine("==> consumer K: the core package alone installs no provider, and says which package to add");
            var k = NewConsumer("k", [Core("")], "Exe", probe);
            if (!Build(k, "k"))
            {
                Fail("K: the core-only consumer did not build");
            }
            else
            {
                ExpectGenerated(k, "K", "ProbeGlobalDocOrm");
                if (Find(Path.Combine(k, "obj"), "OrmLiteProviderRegistration.g.cs").Count != 0)
                    Fail("K: a registration was emitted although no provider package is referenced");
                ExpectProviderList(k, "K", []);
                var report = ReadReport(k, "K");
                Expect(report, "K", "installed", "");
                ExpectNotInstalled(report, "K", "sqlite", "Neemle.OrmLite.Sqlite", "none");
                ExpectNotInstalled(report, "K", "postgres", "Neemle.OrmLite.Postgres", "none");
                ExpectUnset(report, "K", "none");
            }

            Console.WriteLine("==> consumer L: the default provider list feeds the generator the manifests of the referenced providers");
            string[] lease = [.. probe, "Providers/LeaseProbe.cs"];
            var l1 = NewConsumer("l1", sqliteOnly, "Exe", lease);
            if (Build(l1, "l1"))
                Fail("L: a session lock lease compiled in a sqlite-only project although the sqlite manifest declares SessionLock None");
            else if (!Regex.IsMatch(Log("l1"), "ORMLITE016.*SessionLock.*'sqlite'"))
                Fail("L: the sqlite-only project failed, but not on ORMLITE016 naming SessionLock and 'sqlite'");
            var l2 = NewConsumer("l2", postgresOnly, "Exe", lease);
            if (!Build(l2, "l2"))
                Fail("L: a session lock lease did not compile in a postgres-only project although postgres supports it");
            var l3 = NewConsumer("l3", sqliteOnly, "Exe", lease);
            if (!Build(l3, "l3", "-p:OrmLiteProviders=postgres"))
                Fail("L: an explicit OrmLiteProviders did not win over the default provider list");
            else
                ExpectProviderList(l3, "L", ["postgres"]);

            Console.WriteLine("==> consumer M: OrmLiteRegisterProviders=false emits no registration, so the provider is not installed");
            var m = NewConsumer("m", sqliteOnly, "Exe", probe);
            if (!Build(m, "m", "-p:OrmLiteRegisterProviders=false"))
            {
                Fail("M: the opted-out consumer did not build");
            }
            else
            {
                if (Find(Path.Combine(m, "obj"), "OrmLiteProviderRegistration.g.cs").Count != 0)
                    Fail("M: a registration was emitted although OrmLiteRegisterProviders is false");
                var report = ReadReport(m, "M");
                Expect(report, "M", "installed", "");
                ExpectNotInstalled(report, "M", "sqlite", "Neemle.OrmLite.Sqlite", "none");
            }

            Console.WriteLine("==> consumer N: an application that only references a data library gets the registration and no generator");
            var nLib = NewConsumer("n", sqliteOnly, "Library", "Providers/Entities.cs", "Providers/ProviderProbe.cs");
            if (!Build(nLib, "n"))
            {
                Fail("N: the sqlite data library did not build");
            }
            else
            {
                var app = NewDownstream("napp", "n", "App", "Exe");
                File.Copy(Path.Combine(probes, "Providers", "Program.cs"), Path.Combine(app, "Program.cs"));
                if (!Build(app, "napp"))
                {
                    Fail("N: the application over the data library did not build");
                }
                else
                {
                    if (Generated(app) != 0) Fail("N: the application over the data library loaded the generators");
                    ExpectComposerAnalyzer(app, "N", false);
                    ExpectRegistration(app, "N", ["SqliteProviderFactory"], ["PostgresProviderFactory"]);
                    var report = ReadReport(app, "N", "App.dll");
                    Expect(report, "N", "installed", "sqlite");
                    ExpectStarts(report, "N", "sqlite", "ok rows=1 provider=sqlite global=1");
                }
            }

            ExpectVisualBasicConsumer();
        }

        void ExpectBadActorSettingsRefused()
        {
            Console.WriteLine("==> consumer F: an actor setting that breaks the runtime's rule fails the build "
                + "with ORMLITE032");
            foreach (var (name, value) in new[] { ("f1", "Bad"), ("f2", "app.Actor"), ("f3", "app.actor.more") })
            {
                var dir = NewConsumer(name, [Core("")], "Library", "Probe.cs");
                if (Build(dir, name, "-p:OrmLiteActorSetting=" + value))
                    Fail("F: '" + value + "' was accepted as an actor setting");
                else if (!Log(name).Contains("ORMLITE032", StringComparison.Ordinal))
                    Fail("F: '" + value + "' failed the build, but not on ORMLITE032");
            }
        }

        void ExpectVisualBasicConsumer()
        {
            Console.WriteLine("==> consumer V: a Visual Basic project gets no C# file from the package and a "
                + "warning for its actor setting");
            var dir = Path.Combine(work, "v");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "Consumer.vbproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n"
                + "    <TargetFramework>net10.0</TargetFramework>\n    <OutputType>Library</OutputType>\n"
                + "    <NuGetAudit>false</NuGetAudit>\n  </PropertyGroup>\n"
                + "  <ItemGroup>\n    " + Provider("Neemle.OrmLite.Sqlite") + "\n  </ItemGroup>\n</Project>\n");
            File.WriteAllText(Path.Combine(dir, "Probe.vb"), "Public Module Probe\nEnd Module\n");
            File.WriteAllText(Path.Combine(dir, "nuget.config"), NuGetConfig());
            if (!Build(dir, "v", "-p:OrmLiteActorSetting=probe.actor", "-v:n"))
            {
                Fail("V: the Visual Basic consumer did not build");
                return;
            }
            if (Find(Path.Combine(dir, "obj"), "OrmLiteActorSetting.g.cs").Count != 0)
                Fail("V: a C# actor setting initializer was added to a Visual Basic project");
            if (Find(Path.Combine(dir, "obj"), "OrmLiteProviderRegistration.g.cs").Count != 0)
                Fail("V: a C# provider registration was added to a Visual Basic project");
            if (!Log("v").Contains("ORMLITE033", StringComparison.Ordinal))
                Fail("V: the Visual Basic project got no ORMLITE033 warning for its actor setting");
        }

        void RunPackagingShapeConsumers()
        {
            Console.WriteLine("==> consumer O: central package management, the reference carries no version");
            var o = NewConsumer("o", ["<PackageReference Include=\"Neemle.OrmLite\" />"], "Library", "Probe.cs");
            File.WriteAllText(Path.Combine(o, "Directory.Packages.props"),
                "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>"
                + "</PropertyGroup><ItemGroup><PackageVersion Include=\"Neemle.OrmLite\" Version=\"" + version
                + "\" /></ItemGroup></Project>\n");
            ExpectBuilt(o, "o", "O", "central package management");

            Console.WriteLine("==> consumer P: PrivateAssets=all on the reference changes nothing for the project");
            var p = NewConsumer("p", [Core("PrivateAssets=\"all\"")], "Library", "Probe.cs");
            ExpectBuilt(p, "p", "P", "PrivateAssets=all");

            Console.WriteLine("==> consumer Q: a lock file is written, and a locked-mode restore of it succeeds");
            var q = NewConsumer("q", [Core("")], "Library", "Probe.cs");
            if (!Build(q, "q", "-p:RestorePackagesWithLockFile=true"))
                Fail("Q: the consumer did not build while writing its lock file");
            else if (!Build(q, "q2", "-p:RestoreLockedMode=true"))
                Fail("Q: a locked-mode restore of the same consumer failed");
        }

        void ExpectBuilt(string dir, string name, string who, string what)
        {
            if (!Build(dir, name))
            {
                Fail(who + ": the consumer with " + what + " did not build");
                return;
            }
            ExpectGenerated(dir, who, "ProbeNoteOrm");
            ExpectComposerAnalyzer(dir, who, true);
        }

        // ORML-309: a [JsonColumn] builds with no JSON build property, and the roots a consumer lists are kept (once the
        // ORM's attribute is added once, whatever separator the consumer wrote).
        void RunJsonColumnConsumers()
        {
            Console.WriteLine("==> consumers P: a [JsonColumn] needs no JSON build property, and the roots a consumer lists are kept");
            string RootLine(string dir)
            {
                var configs = Find(Path.Combine(dir, "obj"), "*.GeneratedMSBuildEditorConfig.editorconfig");
                return configs.Count == 1
                    ? File.ReadAllLines(configs[0]).FirstOrDefault(l => l.StartsWith("build_property.JsonLiteRootAttributes", StringComparison.Ordinal)) ?? ""
                    : "";
            }

            void ExpectRoots(string dir, string who, bool own)
            {
                var codecs = Find(Path.Combine(dir, "gen"), "JsonLite.Codecs.g.cs");
                if (codecs.Count != 1) { Fail(who + ": JsonLite wrote " + codecs.Count + " codec files, expected one"); return; }
                var text = File.ReadAllText(codecs[0]);
                if (!text.Contains("ProbeLayout", StringComparison.Ordinal)) Fail(who + ": no codec for the [JsonColumn] type ProbeLayout");
                if (own && !text.Contains("ProbeOwn", StringComparison.Ordinal)) Fail(who + ": the consumer's own root was dropped: no codec for ProbeOwn");
                var line = RootLine(dir);
                if (Regex.Matches(line, "Neemle\\.OrmLite\\.JsonColumnAttribute").Count != 1) Fail(who + ": the JsonColumn root is not registered exactly once: " + line);
                if (line.Contains(';', StringComparison.Ordinal)) Fail(who + ": the root list reaches the compiler with a ';', which cuts it at the first entry: " + line);
                var listValue = line.Contains('=', StringComparison.Ordinal) ? line[(line.IndexOf('=', StringComparison.Ordinal) + 1)..].Trim() : "";
                if (listValue.Contains(",,", StringComparison.Ordinal) || listValue.StartsWith(',') || listValue.EndsWith(','))
                    Fail(who + ": the root list reaches the compiler with an empty entry: " + line);
                if (own && !line.Contains("PackConsumer.OwnRootAttribute", StringComparison.Ordinal)) Fail(who + ": the consumer's own root attribute is not in the list: " + line);
                var entities = EntitySources(dir, "ProbeBoardOrm");
                if (entities.Count == 0) Fail(who + ": the entity ProbeBoard has no generated repository");
                else if (!File.ReadAllText(entities[0]).Contains("global::Neemle.JsonLite.JsonCodec.Read<global::PackConsumer.ProbeLayout>(", StringComparison.Ordinal))
                    Fail(who + ": the generated mapper does not read ProbeLayout through Neemle.JsonLite.JsonCodec");
            }

            var p1 = NewConsumer("p1", [Core("")], "Library", "Probe.cs", "JsonProbe.cs");
            if (!Build(p1, "p1")) Fail("P1: a [JsonColumn] consumer with no JSON build property did not build");
            else ExpectRoots(p1, "P1", false);

            var p2 = NewConsumer("p2", [Core("")], "Library", "Probe.cs", "JsonProbe.cs");
            File.WriteAllText(Path.Combine(p2, "Directory.Build.props"),
                "<Project><PropertyGroup><JsonLiteRootAttributes>PackConsumer.OwnRootAttribute;Neemle.OrmLite.JsonColumnAttribute</JsonLiteRootAttributes></PropertyGroup></Project>\n");
            if (!Build(p2, "p2")) Fail("P2: a consumer that lists a root and the ORM's attribute with ';' did not build");
            else ExpectRoots(p2, "P2", true);

            // The consumer's own list, written over several lines with every separator at once, keeps each root and the ORM's once.
            var p4 = NewConsumer("p4", [Core("")], "Library", "Probe.cs", "JsonProbe.cs");
            File.WriteAllText(Path.Combine(p4, "Directory.Build.props"),
                "<Project><PropertyGroup><JsonLiteRootAttributes>\n    PackConsumer.OwnRootAttribute;;\r\n\tOther.UnusedAttribute,,\n    Another.UnusedAttribute\t;\n</JsonLiteRootAttributes></PropertyGroup></Project>\n");
            if (!Build(p4, "p4")) Fail("P4: a consumer whose root list spans several lines with mixed separators did not build");
            else ExpectRoots(p4, "P4", true);

            var p3 = NewConsumer("p3", [Core("")], "Library", "Probe.cs", "JsonProbe.cs");
            if (!Build(p3, "p3", "-p:JsonLiteRootAttributes=PackConsumer.OwnRootAttribute%3BOther.UnusedAttribute"))
                Fail("P3: a consumer that passes its roots as a global property did not build");
            else ExpectRoots(p3, "P3", true);
        }

        // Section 803 reviewer check (ORML-309 FULL round 1, T7, Speed): a consumer that excluded the ORM's analyzers should not
        // also load another package's generator. First run on the candidate: FAILED (consumer B loads it, as architecture
        // decision D4 chose). HELD per section 803.8: the routing item ORML-396 owes the decision. Set HeldForOrml396 to null
        // together with the landing of ORML-396; the check must then pass.
        void ExpectNoJsonLiteGenerator(string dir, string who)
        {
            var (code, output) = Run(dir, ["dotnet", "msbuild", "-t:Compile", "-p:Configuration=Release", "-p:UseSharedCompilation=false", "-nodeReuse:false", "-getItem:Analyzer"]);
            var start = output.IndexOf('{', StringComparison.Ordinal);
            if (code != 0 || start < 0)
            {
                Fail(who + ": the analyzer list could not be read (exit " + code + ")");
                return;
            }
            using var document = JsonDocument.Parse(output[start..]);
            var analyzers = (document.RootElement.GetProperty("Items").TryGetProperty("Analyzer", out var listed) ? listed.EnumerateArray() : Enumerable.Empty<JsonElement>())
                .Select(item => item.GetProperty("Identity").GetString() ?? "").ToList();
            if (analyzers.Any(a => IsFile(a, "neemle.jsonlite.generator.dll")))
                Fail(who + ": Neemle.JsonLite's generator loads in a project that excluded the ORM's analyzers: " + string.Join(';', analyzers));
        }

        void ExpectComposerAnalyzer(string dir, string who, bool expected)
        {
            var (code, output) = Run(dir, ["dotnet", "msbuild", "-t:Compile", "-p:Configuration=Release", "-p:UseSharedCompilation=false", "-nodeReuse:false", "-getItem:Analyzer"]);
            var start = output.IndexOf('{', StringComparison.Ordinal);
            if (code != 0 || start < 0)
            {
                Fail(who + ": the analyzer list could not be read (exit " + code + "): " + output.Trim());
                return;
            }
            using var document = JsonDocument.Parse(output[start..]);
            var analyzers = (document.RootElement.GetProperty("Items").TryGetProperty("Analyzer", out var listed) ? listed.EnumerateArray() : Enumerable.Empty<JsonElement>())
                .Select(item => item.GetProperty("Identity").GetString() ?? "").ToList();
            // Two generators need it (the ORM's and JsonLite's), and each adds it only when it is not there: never twice.
            // Where the ORM's generator is not loaded, JsonLite's may still be (it is the ORM's dependency, which a
            // ExcludeAssets or a PrivateAssets on the ORM reference does not reach), so there it is one or none.
            var count = analyzers.Count(a => IsFile(a, "neemle.csharpcomposer.dll"));
            if (count > 1) Fail(who + ": Neemle.CSharpComposer reaches the compiler as an analyzer " + count + " times: " + string.Join(';', analyzers));
            if (count == 0 && expected) Fail(who + ": Neemle.CSharpComposer does not reach the compiler as an analyzer, so the generator cannot load it: " + string.Join(';', analyzers));
        }

        List<string> EntitySources(string dir, string type) =>
            Find(Path.Combine(dir, "gen"), "OrmLite.Entities.*.g.cs")
                .Where(f => Regex.IsMatch(Path.GetFileName(f), @"\AOrmLite\.Entities\.[0-9]{4,}\.g\.cs\z"))
                .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\bclass\s+@?" + Regex.Escape(type) + @"\b"))
                .ToList();

        void ExpectGenerated(string dir, string who, params string[] alsoExpected)
        {
            foreach (var type in new[] { "ProbeDocOrm" }.Concat(alsoExpected))
                if (EntitySources(dir, type).Count == 0)
                    Fail(who + ": numeric entity sources do not declare " + type + " (analyzer unreachable)");
        }

        void ExpectRegistration(string dir, string who, string[] present, string[] absent)
        {
            var files = Find(Path.Combine(dir, "obj"), "OrmLiteProviderRegistration.g.cs");
            if (files.Count != 1)
            {
                Fail(who + ": expected one emitted provider registration, found " + files.Count);
                return;
            }
            var text = File.ReadAllText(files[0]);
            if (!text.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", StringComparison.Ordinal))
                Fail(who + ": the emitted registration is not a module initializer");
            foreach (var name in present)
                if (!text.Contains("global::Neemle.OrmLite." + FactoryNamespace(name) + "." + name + ".Register();", StringComparison.Ordinal))
                    Fail(who + ": the emitted registration does not call " + name);
            foreach (var name in absent)
                if (text.Contains(name, StringComparison.Ordinal))
                    Fail(who + ": the emitted registration names " + name + ", which this project does not reference");
        }

        static string FactoryNamespace(string factory) => factory.Replace("ProviderFactory", "", StringComparison.Ordinal);

        void ExpectProviderList(string dir, string who, string[] expected)
        {
            var files = Find(Path.Combine(dir, "obj"), "*.GeneratedMSBuildEditorConfig.editorconfig");
            var line = files.SelectMany(File.ReadAllLines).FirstOrDefault(x => x.StartsWith("build_property.OrmLiteProviders", StringComparison.Ordinal));
            var value = (line?.Split('=', 2)[1] ?? "").Trim();
            var got = value.Split([';', ','], StringSplitOptions.RemoveEmptyEntries)
                .Order(StringComparer.Ordinal).ToArray();
            if (!got.SequenceEqual(expected.Order(StringComparer.Ordinal)))
                Fail(who + ": the generator sees OrmLiteProviders '" + string.Join(';', got) + "', expected '" + string.Join(';', expected) + "'");
        }

        Dictionary<string, string> ReadReport(string dir, string who, string dll = "Consumer.dll")
        {
            var (code, output) = Run(dir, ["dotnet", Path.Combine("bin", "Release", "net10.0", dll)]);
            var report = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in output.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var at = line.IndexOf('=', StringComparison.Ordinal);
                if (at > 0) report[line[..at]] = line[(at + 1)..];
            }
            if (code != 0 || !report.ContainsKey("installed"))
                Fail(who + ": the consumer exited " + code + " without a report: " + output.Trim());
            return report;
        }

        void Expect(Dictionary<string, string> report, string who, string key, string expected)
        {
            if (!report.TryGetValue(key, out var got) || got != expected)
                Fail(who + ": " + key + " is '" + (got ?? "missing") + "', expected '" + expected + "'");
        }

        void ExpectStarts(Dictionary<string, string> report, string who, string key, string prefix)
        {
            if (!report.TryGetValue(key, out var got) || !got.StartsWith(prefix, StringComparison.Ordinal))
                Fail(who + ": " + key + " is '" + (got ?? "missing") + "', expected it to start with '" + prefix + "'");
        }

        void ExpectNotInstalled(Dictionary<string, string> report, string who, string provider, string package, string installed)
        {
            var expected = "InvalidOperationException: provider '" + provider + "' is not installed; add the package " + package
                + " to the application project (referencing the package registers the provider). Installed providers: " + installed + ".";
            Expect(report, who, provider, expected);
        }

        void ExpectUnset(Dictionary<string, string> report, string who, string installed)
        {
            var expected = "InvalidOperationException: no provider is configured: set OrmLite:Provider to one of the installed providers. Installed providers: "
                + installed + ". There is no default provider.";
            Expect(report, who, "unset", expected);
        }

        void ExpectOutput(string dir, string expected, string who)
        {
            var (code, output) = Run(dir, ["dotnet", Path.Combine("bin", "Release", "net10.0", "Consumer.dll")]);
            var got = output.Replace("\r", "").Replace("\n", "");
            if (code != 0 || got != expected) Fail("E: " + who + " printed '" + got + "', expected " + expected);
        }

        string Core(string assets) => "<PackageReference Include=\"Neemle.OrmLite\" Version=\"" + version + "\" " + assets + " />";

        string Provider(string id) => "<PackageReference Include=\"" + id + "\" Version=\"" + version + "\" />";

        string NuGetConfig() =>
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources>\n    <clear />\n    <add key=\"fresh\" value=\"" + feed + "\" />\n"
            + (ambient is null ? "" : "    <add key=\"ambient\" value=\"" + ambient + "\" />\n")
            + "  </packageSources>\n"
            + (ambient is null ? "" : "  <packageSourceMapping>\n    <packageSource key=\"fresh\">\n      <package pattern=\"Neemle.OrmLite*\" />\n    </packageSource>\n    <packageSource key=\"ambient\">\n      <package pattern=\"*\" />\n    </packageSource>\n  </packageSourceMapping>\n")
            + "</configuration>\n";

        string NewConsumer(string name, string[] references, string outputType, params string[] sources)
        {
            var dir = Path.Combine(work, name);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "Consumer.csproj"),
                File.ReadAllText(Path.Combine(probes, "Consumer.csproj.template"))
                    .Replace("__REFERENCES__", string.Join("\n    ", references)).Replace("__OUTPUT__", outputType));
            foreach (var source in sources) File.Copy(Path.Combine(probes, source), Path.Combine(dir, Path.GetFileName(source)));
            File.WriteAllText(Path.Combine(dir, "nuget.config"), NuGetConfig());
            return dir;
        }

        string NewDownstream(string name, string upstream, string assembly, string outputType)
        {
            var dir = Path.Combine(work, name);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, assembly + ".csproj"), $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <OutputType>{{outputType}}</OutputType>
                    <AssemblyName>{{assembly}}</AssemblyName>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
                    <CompilerGeneratedFilesOutputPath>$(MSBuildProjectDirectory)/gen</CompilerGeneratedFilesOutputPath>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                  <ItemGroup>
                    <Compile Remove="gen/**" />
                    <ProjectReference Include="../{{upstream}}/Consumer.csproj" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(dir, "nuget.config"), NuGetConfig());
            return dir;
        }

        bool Build(string dir, string name, params string[] extra)
        {
            var (code, output) = Run(dir,
                ["dotnet", "build", "-c", "Release", "-v", "q", "--nologo", "-p:UseSharedCompilation=false", "-nodeReuse:false", .. extra]);
            File.WriteAllText(Path.Combine(work, name + ".log"), output);
            if (code != 0 && !failedBuildExpected(name))
            {
                var lines = output.Split('\n');
                Console.Error.WriteLine(string.Join('\n', lines.Skip(Math.Max(0, lines.Length - 30))));
            }
            return code == 0;
        }

        static bool failedBuildExpected(string name) => name is "c" or "d2" or "l1" or "f1" or "f2" or "f3";

        string Log(string name) => File.ReadAllText(Path.Combine(work, name + ".log"));
        int Generated(string dir) => Find(Path.Combine(dir, "gen"), "OrmLite.*.g.cs").Count;

        (int Code, string Output) Run(string dir, string[] command)
        {
            var info = new ProcessStartInfo(command[0])
            {
                WorkingDirectory = dir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in command.Skip(1)) info.ArgumentList.Add(arg);
            foreach (var (key, value) in env) info.Environment[key] = value;
            using var process = Process.Start(info)!;
            var stderr = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, stdout + stderr.Result);
        }
    }
    finally
    {
        try { Directory.Delete(work, recursive: true); } catch (IOException) { }
    }

    if (failed)
    {
        Console.Error.WriteLine("FAIL: PackConsumer matrix");
        return 1;
    }
    Console.WriteLine(
        "PASS: PackConsumer matrix (Composer from the cache, default, runtime-only, "
        + "analyzer-only, default tenant, actor setting, bad actor settings, Visual Basic, "
        + "downstream, central package management, PrivateAssets=all, lock file, "
        + "sqlite-only, postgres-only, both, core-only, default provider list, "
        + "opt-out, application over a data library).");
    return 0;
}

// The item identity is a path in the separator of the platform that built it: compare the file name only.
static bool IsFile(string identity, string file) =>
    string.Equals(Path.GetFileName(identity.Replace('\\', '/')), file, StringComparison.OrdinalIgnoreCase);

// A nuget.config or a global.json inside the demo would change where the packages or the SDK come from.
static List<string> StrayConfigs(string demo) =>
    Directory.EnumerateFiles(demo, "*", SearchOption.AllDirectories)
        .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".demo-packages"))
        .Where(f => Path.GetFileName(f).ToLowerInvariant() is "nuget.config" or "global.json")
        .Select(f => Path.GetRelativePath(demo, f)).ToList();

static List<string> Find(string dir, string pattern) =>
    Directory.Exists(dir) ? Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories).ToList() : [];

static List<string> ReadEntryNames(string nupkg)
{
    using var zip = ZipFile.OpenRead(nupkg);
    return zip.Entries
        .Select(e => e.FullName)
        .Where(n => !n.EndsWith('/') && n is not "[Content_Types].xml" and not "_rels/.rels"
            && !n.StartsWith("package/services/", StringComparison.Ordinal) && !n.EndsWith(".nuspec", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal)
        .ToList();
}

static string ReadNuspec(string nupkg)
{
    using var zip = ZipFile.OpenRead(nupkg);
    var entry = zip.Entries.First(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
    using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
    return reader.ReadToEnd();
}

// The bytes of an entry as Latin-1 text, one char per byte, so that two texts are equal exactly when their bytes are.
static string ReadEntryRaw(string nupkg, string name)
{
    using var zip = ZipFile.OpenRead(nupkg);
    var entry = zip.GetEntry(name) ?? throw new FileNotFoundException(name + " is not in " + nupkg);
    using var stream = entry.Open();
    using var memory = new MemoryStream();
    stream.CopyTo(memory);
    return Encoding.Latin1.GetString(memory.ToArray());
}

static string ReadEntry(string nupkg, string name)
{
    using var zip = ZipFile.OpenRead(nupkg);
    var entry = zip.GetEntry(name) ?? throw new FileNotFoundException(name + " is not in " + nupkg);
    using var reader = new StreamReader(entry.Open(), new UTF8Encoding(false));
    return reader.ReadToEnd();
}
