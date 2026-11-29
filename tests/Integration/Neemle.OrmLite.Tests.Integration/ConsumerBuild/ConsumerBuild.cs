using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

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

    private static int counter;

    private static string? Feed => Environment.GetEnvironmentVariable(PackagesVariable) is { Length: > 0 } s ? s : null;

    public static bool Available => Feed is not null;

    /// <summary>
    /// Builds a consumer whose one source file is <paramref name="source"/>. The source marks the token the compiler is
    /// expected to report with <c>/*@*/</c> right before it; the mark is removed and its line and column are returned.
    /// </summary>
    public static Result Build(string source)
    {
        var feed = Path.GetFullPath(Feed ?? throw new InvalidOperationException(PackagesVariable + " is not set"));
        var version = CoreVersion(feed);
        var dir = Path.Combine(Work.Value, "c" + Interlocked.Increment(ref counter));
        Directory.CreateDirectory(dir);
        var (text, at) = Unmark(source);
        File.WriteAllText(Path.Combine(dir, FixtureFile), text);
        File.WriteAllText(Path.Combine(dir, "Consumer.csproj"),
            File.ReadAllText(Path.Combine(Root.Value, "tests", "PackConsumer", "Consumer.csproj.template"))
                .Replace("__OUTPUT__", "Library")
                .Replace("__REFERENCES__", "<PackageReference Include=\"Neemle.OrmLite\" Version=\"" + version + "\" />"));
        File.WriteAllText(Path.Combine(dir, "nuget.config"), NuGetConfig(feed));
        var (code, output) = Run(dir);
        AssertSameGenerator(version);
        var errors = ErrorLine().Matches(output)
            .Select(m => new Error(Path.GetFileName(m.Groups["file"].Value), int.Parse(m.Groups["line"].Value),
                int.Parse(m.Groups["column"].Value), m.Groups["id"].Value, m.Groups["message"].Value))
            .Distinct()
            .ToList();
        var ids = OrmLiteId().Matches(output).Select(m => m.Value).Distinct().ToList();
        var written = new[] { "bin", "obj" }
            .Any(o => File.Exists(Path.Combine(dir, o, "Release", "net10.0", "Consumer.dll")));
        return new Result(code, errors, ids, written, at, output);
    }

    private static (string Text, (int Line, int Column) At) Unmark(string source)
    {
        var index = source.IndexOf(Mark, StringComparison.Ordinal);
        if (index < 0 || source.IndexOf(Mark, index + 1, StringComparison.Ordinal) >= 0)
            throw new ArgumentException("the fixture must carry exactly one " + Mark + " mark", nameof(source));
        var before = source[..index];
        var line = before.Count(c => c == '\n') + 1;
        var column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (before + source[(index + Mark.Length)..], (line, column));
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
        var ambient = new[]
            {
                Environment.GetEnvironmentVariable("NUGET_PACKAGES"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
            }
            .First(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p));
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
    private static (int Code, string Output) Run(string dir)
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
        foreach (var key in info.Environment.Keys.Where(k => k.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)).ToList())
            info.Environment.Remove(key);
        info.Environment["NUGET_PACKAGES"] = Packages;
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout + stderr.Result);
    }

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
        throw new InvalidOperationException("Neemle.OrmLite.slnx not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex(@"^Neemle\.OrmLite\.(?<version>\d[^/\\]*)\.nupkg$")]
    private static partial Regex CorePackage();

    [GeneratedRegex(@"^(?<file>[^\r\n]+?)\((?<line>\d+),(?<column>\d+)\): error (?<id>[A-Z]+\d+): (?<message>[^\r\n]*?) \[[^\r\n]*\]\r?$",
        RegexOptions.Multiline)]
    private static partial Regex ErrorLine();

    [GeneratedRegex(@"ORMLITE\d{3}")]
    private static partial Regex OrmLiteId();

    internal sealed record Error(string File, int Line, int Column, string Id, string Message);

    internal sealed record Result(int ExitCode, IReadOnlyList<Error> Errors, IReadOnlyList<string> OrmLiteIds,
        bool AssemblyWritten, (int Line, int Column) Marked, string Output)
    {
        /// <summary>
        /// The build failed with exactly one compiler error, <paramref name="id"/> at the marked token of the fixture
        /// file with <paramref name="fragment"/> in its message; no assembly was written and no other ORMLITE id was
        /// reported anywhere in the build output.
        /// </summary>
        public void AssertRefused(string id, string fragment)
        {
            Assert.True(ExitCode != 0, "the consumer build succeeded:\n" + Output);
            var error = Assert.Single(Errors);
            Assert.Equal((FixtureFile, Marked.Line, Marked.Column, id), (error.File, error.Line, error.Column, error.Id));
            Assert.Contains(fragment, error.Message, StringComparison.Ordinal);
            Assert.Equal([id], OrmLiteIds);
            Assert.False(AssemblyWritten, "the refused consumer build wrote its assembly");
        }
    }
}
