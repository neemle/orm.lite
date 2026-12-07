using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

/// <summary>
/// A real consumer build of the PACKED Neemle.OrmLite (TL ruling f6938f06, section 2b): an SDK-style project made from
/// tests/PackConsumer/Consumer.csproj.template takes the package from the local feed named by ORMLITE_TEST_PACKAGES
/// (the folder `dotnet pack` fills), restores it into a package folder of its own, and is built by a child
/// `dotnet build`. The compiler runs as a short-lived child process (no build server, no shared compilation), so the
/// generator inside the package runs there and exits with it. What a test sees is what a user sees: the exit code,
/// the compiler's error lines and whether an assembly was written. Without ORMLITE_TEST_PACKAGES the tests skip, and
/// the CI step's witness list fails the job when they did not pass.
/// </summary>
internal static partial class ConsumerBuild
{
    public const string PackagesVariable = "ORMLITE_TEST_PACKAGES";

    private const string FixtureFile = "Fixture.cs";

    private const string Mark = "/*@*/";

    private static readonly Lazy<string> Root = new(FindRoot);

    private static readonly Lazy<string> Work = new(() => Directory.CreateTempSubdirectory("ormlite-consumer-").FullName);

    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(10);

    private static int counter;

    private static string? Feed => Environment.GetEnvironmentVariable(PackagesVariable) is { Length: > 0 } s ? s : null;

    public static bool Available => Feed is not null;

    /// <summary>
    /// Builds a consumer whose one source file is <paramref name="source"/>, in namespace Consumer with
    /// <c>using Neemle.OrmLite</c> (the in-process driver of Mapping/ reads the same text in namespace Fixture). The
    /// source marks each token the compiler is expected to report with <c>/*@*/</c> right before it; the marks are removed
    /// and their lines and columns are returned. A <paramref name="library"/> is built as a project of its own (namespace
    /// Library, no ORM reference) that the consumer references, for a model or class from another assembly. A provider
    /// package named in <paramref name="providerPackages"/> ("Sqlite", "Postgres") is referenced too, which brings its
    /// capability manifest and with it the capability analyzer.
    /// </summary>
    public static Result Build(string source, string? library = null, params string[] providerPackages) =>
        BuildWith(new Setup(), source, library, providerPackages);

    /// <summary>The same build with the project's LangVersion set (for example "13"; the default is the SDK's, C# 14).</summary>
    public static Result BuildAt(string langVersion, string source, params string[] providerPackages) =>
        BuildWith(new Setup("<LangVersion>" + langVersion + "</LangVersion>"), source, null, providerPackages);

    /// <summary>
    /// What a consumer sets besides its source: project properties, global properties of the build command, and
    /// <see cref="Body"/>, more project elements after the template's ItemGroup (an ItemGroup with a package reference
    /// of its own, a target).
    /// </summary>
    internal sealed record Setup(string ProjectProperties = "", params string[] GlobalProperties)
    {
        public string Body { get; init; } = "";
    }

    /// <summary>The Neemle.JsonLite version the library depends on: the one Directory.Build.props names.</summary>
    internal static string JsonLiteVersion() =>
        XDocument.Load(Path.Combine(Root.Value, "Directory.Build.props")).Descendants()
            .Single(e => e.Name.LocalName == "OrmLiteJsonLiteVersion").Value.Trim();

    /// <summary>
    /// <see cref="Build"/> with project properties written into the consumer's own PropertyGroup (as a user's project file
    /// sets them) and global properties passed as <c>-p:</c> on the build command.
    /// </summary>
    internal static Result BuildWith(Setup setup, string source, string? library = null, params string[] providerPackages)
    {
        var feed = Path.GetFullPath(Feed ?? throw new InvalidOperationException(PackagesVariable + " is not set"));
        var version = CoreVersion(feed);
        var dir = Path.Combine(Work.Value, "c" + Interlocked.Increment(ref counter));
        var consumer = Path.Combine(dir, "Consumer");
        Directory.CreateDirectory(consumer);
        var (text, marks) = source.Contains(Mark, StringComparison.Ordinal)
            ? Unmark(Prefix + source)
            : (Prefix + source, (IReadOnlyList<(int Line, int Column)>)[]);
        File.WriteAllText(Path.Combine(consumer, FixtureFile), text);
        var references = "<PackageReference Include=\"Neemle.OrmLite\" Version=\"" + version + "\" />";
        foreach (var provider in providerPackages)
            references += "\n    <PackageReference Include=\"Neemle.OrmLite." + provider + "\" Version=\"" + version + "\" />";
        if (library is not null)
        {
            var lib = Path.Combine(dir, "Library");
            Directory.CreateDirectory(lib);
            File.WriteAllText(Path.Combine(lib, "Library.cs"), "namespace Library;\n" + library);
            File.WriteAllText(Path.Combine(lib, "Library.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>"
                + "<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><NuGetAudit>false</NuGetAudit>"
                + "</PropertyGroup></Project>\n");
            references += "\n    <ProjectReference Include=\"../Library/Library.csproj\" />";
        }
        File.WriteAllText(Path.Combine(consumer, "Consumer.csproj"),
            File.ReadAllText(Path.Combine(Root.Value, "tests", "PackConsumer", "Consumer.csproj.template"))
                .Replace("__OUTPUT__", "Library")
                .Replace("</PropertyGroup>", setup.ProjectProperties + "</PropertyGroup>")
                .Replace("__REFERENCES__", references)
                .Replace("</Project>", setup.Body + "</Project>"));
        File.WriteAllText(Path.Combine(dir, "nuget.config"), NuGetConfig(feed));
        var (code, output) = Run(consumer, setup.GlobalProperties);
        AssertSameGenerator(version);
        var errors = ErrorLine().Matches(output)
            .Select(m => new Error(Path.GetFileName(m.Groups["file"].Value), int.Parse(m.Groups["line"].Value),
                int.Parse(m.Groups["column"].Value), m.Groups["id"].Value, m.Groups["message"].Value))
            .Distinct()
            .ToList();
        var ids = OrmLiteId().Matches(output).Select(m => m.Value).Distinct().ToList();
        var written = new[] { "bin", "obj" }
            .Any(o => File.Exists(Path.Combine(consumer, o, "Release", "net10.0", "Consumer.dll")));
        return new Result(code, errors, ids, written, marks, output)
        {
            GeneratedDirectory = Path.Combine(consumer, "gen"),
        };
    }

    private const string Prefix = "using Neemle.OrmLite;\nnamespace Consumer;\n";

    /// <summary>The fixture text without its marks, and the line and column (1-based) each mark stood at.</summary>
    internal static (string Text, IReadOnlyList<(int Line, int Column)> Marks) Unmark(string source)
    {
        var marks = new List<(int, int)>();
        var text = new System.Text.StringBuilder();
        var rest = source;
        for (var index = rest.IndexOf(Mark, StringComparison.Ordinal); index >= 0;
             index = rest.IndexOf(Mark, StringComparison.Ordinal))
        {
            text.Append(rest[..index]);
            var before = text.ToString();
            marks.Add((before.Count(c => c == '\n') + 1, before.Length - (before.LastIndexOf('\n') + 1) + 1));
            rest = rest[(index + Mark.Length)..];
        }
        if (marks.Count == 0) throw new ArgumentException("the fixture carries no " + Mark + " mark", nameof(source));
        return (text.Append(rest).ToString(), marks);
    }

    // The one core package of the feed, Neemle.OrmLite.<version>.nupkg; the provider packages carry one more name part.
    private static string CoreVersion(string feed)
    {
        var versions = Directory.GetFiles(feed, "Neemle.OrmLite.*.nupkg")
            .Select(p => CorePackage().Match(Path.GetFileName(p)))
            .Where(m => m.Success)
            .Select(m => m.Groups["version"].Value)
            .ToList();
        Assert.True(versions.Count == 1, "the feed " + feed + " must hold exactly one Neemle.OrmLite package, it holds "
            + versions.Count);
        return versions[0];
    }

    // The packed generator is the Release build this run measures: the analyzer the consumer restored has the MVID of
    // src/Generator/bin/Release/net10.0/Neemle.OrmLite.Generator.dll, so its coverage maps to that build.
    private static void AssertSameGenerator(string version)
    {
        var packed = Path.Combine(Packages, "neemle.ormlite", version.ToLowerInvariant(), "analyzers", "dotnet", "cs",
            "Neemle.OrmLite.Generator.dll");
        var built = Path.Combine(Root.Value, "src", "Generator", "bin", "Release", "net10.0", "Neemle.OrmLite.Generator.dll");
        Assert.True(File.Exists(packed), "the consumer did not restore the packed generator at " + packed);
        Assert.True(File.Exists(built), "there is no Release build of the generator at " + built);
        Assert.Equal(Mvid(built), Mvid(packed));
    }

    private static Guid Mvid(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        return reader.GetGuid(reader.GetModuleDefinition().Mvid);
    }

    private static string Packages => Path.Combine(Work.Value, "packages");

    // The fresh feed gives the Neemle.OrmLite packages; every other package (the composer the core depends on, and the
    // SDK's own) comes from the package cache the solution was restored into, as for scripts/PackCheck.cs.
    private static string NuGetConfig(string feed)
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("NUGET_PACKAGES"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
        };
        var ambient = candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
            ?? throw new InvalidOperationException(
                "no package cache for the consumer: NUGET_PACKAGES and the user package folder are both absent ("
                + string.Join(", ", candidates.Select(c => c ?? "unset")) + "); restore the solution first");
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources>\n    <clear />\n"
            + "    <add key=\"fresh\" value=\"" + feed + "\" />\n    <add key=\"ambient\" value=\"" + ambient + "\" />\n"
            + "  </packageSources>\n  <packageSourceMapping>\n"
            + "    <packageSource key=\"fresh\">\n      <package pattern=\"Neemle.OrmLite*\" />\n    </packageSource>\n"
            + "    <packageSource key=\"ambient\">\n      <package pattern=\"*\" />\n    </packageSource>\n"
            + "  </packageSourceMapping>\n</configuration>\n";
    }

    // No build server and no shared compilation: csc is a child process that starts and exits with this build, and it
    // inherits this process's environment (a coverage profiler included). The MSBuild variables the test host may carry
    // from its own `dotnet test` are left out, so the consumer is built as a user builds it.
    private static (int Code, string Output) Run(string dir, string[] globalProperties)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "build", "-c", "Release", "-v", "q", "--nologo", "-nr:false",
            "-p:UseSharedCompilation=false" })
            info.ArgumentList.Add(arg);
        foreach (var property in globalProperties) info.ArgumentList.Add("-p:" + property);
        foreach (var key in info.Environment.Keys.Where(k => k.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)).ToList())
            info.Environment.Remove(key);
        info.Environment["NUGET_PACKAGES"] = Packages;
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEndAsync();
        // A hung build ends the test with a message of its own instead of holding the step until its timeout.
        if (!process.WaitForExit(BuildTimeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("the consumer build in " + dir + " did not end within " + BuildTimeout);
        }
        process.WaitForExit();
        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
        throw new InvalidOperationException("Neemle.OrmLite.slnx not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex(@"^Neemle\.OrmLite\.(?<version>\d[^/\\]*)\.nupkg$")]
    private static partial Regex CorePackage();

    [GeneratedRegex(@"^(?<file>[^\r\n]+?)\((?<line>\d+),(?<column>\d+)\): error (?<id>[A-Z]+\d+): (?<message>[^\r\n]*) \[[^\[\]\r\n]*\.csproj\]\r?$",
        RegexOptions.Multiline)]
    private static partial Regex ErrorLine();

    [GeneratedRegex(@"ORMLITE\d{3}")]
    private static partial Regex OrmLiteId();

    internal sealed record Error(string File, int Line, int Column, string Id, string Message);

    internal sealed record Result(int ExitCode, IReadOnlyList<Error> Errors, IReadOnlyList<string> OrmLiteIds,
        bool AssemblyWritten, IReadOnlyList<(int Line, int Column)> Marks, string Output)
    {
        internal string GeneratedDirectory { get; init; } = "";

        internal string ReadGeneratedSources() => string.Join("\n", Directory
            .EnumerateFiles(GeneratedDirectory, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));

        /// <summary>
        /// The build failed with Neemle.JsonLite's diagnostic <paramref name="id"/> naming <paramref name="type"/>, the ORM
        /// reported no ORMLITE id of its own (it adds no fallback), and no assembly was written. A framework type is
        /// reported without a location, so the diagnostic is matched by its id and the type name in its text.
        /// </summary>
        public void AssertRefusedByJsonLite(string id, string type)
        {
            Assert.True(ExitCode != 0, "the consumer build succeeded:\n" + Output);
            var line = Output.Split('\n').FirstOrDefault(l => l.Contains("error " + id + ":", StringComparison.Ordinal)
                && l.Contains(type, StringComparison.Ordinal));
            Assert.True(line is not null, "no " + id + " naming " + type + " in:\n" + Output);
            Assert.Empty(OrmLiteIds);
            Assert.False(AssemblyWritten, "the refused consumer build wrote its assembly");
        }

        /// <summary>
        /// The build failed, and its compiler errors are exactly one per fragment: each is <paramref name="id"/>,
        /// stands at one of the marked tokens of the fixture file, and carries its fragment in its message; every
        /// mark has one. No assembly was written and no other ORMLITE id was reported anywhere in the build output.
        /// </summary>
        public void AssertRefused(string id, params string[] fragments) => AssertRefusedNaming(id, [], fragments);

        /// <summary>
        /// <see cref="AssertRefused"/> for a message that itself names other ORMLITE ids (ORML-521: the variant's own
        /// [Version] message names ORMLITE042): the build output may then hold exactly <paramref name="id"/> and those
        /// <paramref name="named"/> ids, and no other. Every other check is unchanged.
        /// </summary>
        public void AssertRefusedNaming(string id, string[] named, params string[] fragments)
        {
            Assert.True(ExitCode != 0, "the consumer build succeeded:\n" + Output);
            Assert.True(Errors.Count == fragments.Length,
                "expected " + fragments.Length + " error(s), the build reported:\n" + Output);
            foreach (var error in Errors)
            {
                Assert.Equal((FixtureFile, id), (error.File, error.Id));
                Assert.Contains((error.Line, error.Column), Marks);
            }
            foreach (var fragment in fragments.Distinct())
                Assert.Equal(fragments.Count(f => f == fragment),
                    Errors.Count(e => e.Message.Contains(fragment, StringComparison.Ordinal)));
            Assert.All(Marks, m => Assert.Contains(Errors, e => (e.Line, e.Column) == m));
            if (named.Length == 0) Assert.Equal([id], OrmLiteIds);
            else Assert.Equal(new[] { id }.Concat(named).Order(StringComparer.Ordinal),
                OrmLiteIds.Order(StringComparer.Ordinal));
            Assert.False(AssemblyWritten, "the refused consumer build wrote its assembly");
        }
    }

    /// <summary>One refusal arm: the fixture source (marked), its id and one message fragment per expected error.</summary>
    internal sealed record Refusal(string Id, string[] Fragments, string Source, string? Library = null,
        string[]? Named = null)
    {
        public void AssertRefused() => Build(Source, Library).AssertRefusedNaming(Id, Named ?? [], Fragments);
    }
}
