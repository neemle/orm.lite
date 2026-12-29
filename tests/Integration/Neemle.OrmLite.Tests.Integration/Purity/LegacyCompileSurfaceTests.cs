// Provenance: ORML-329, FULL, round 2.
using System.Diagnostics;
using System.Text.Json;
using Neemle.OrmLite.Tests.Integration.Maintenance;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Purity;

public sealed class LegacyCompileSurfaceTests
{
    [Fact]
    public async Task Legacy_does_not_compile_unused_migrated_helpers()
    {
        var root = Repository.Root;
        var project = Path.Combine(root, "tests", "Tests", "Tests.csproj");
        var common = Path.Combine(root, "tests", "Common");

        string[] migrated =
        [
            "FixtureDocument.cs",
            "FixtureJob.cs",
            "FixturePriority.cs",
            "FixtureWidget.cs",
            "JsonbGeneratorRun.cs"
        ];

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        start.ArgumentList.Add("msbuild");
        start.ArgumentList.Add(project);
        start.ArgumentList.Add("-nologo");
        start.ArgumentList.Add("-verbosity:quiet");
        start.ArgumentList.Add("-getItem:Compile");

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("Could not start MSBuild.");

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();

        var output = await stdout;
        var errors = await stderr;
        Assert.True(process.ExitCode == 0, errors + Environment.NewLine + output);

        using var document = JsonDocument.Parse(output);

        var compiled = document.RootElement
            .GetProperty("Items")
            .GetProperty("Compile")
            .EnumerateArray()
            .Select(item => Path.GetFullPath(
                item.GetProperty("FullPath").GetString()!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.NotEmpty(compiled);

        var unexpected = migrated
            .Where(name => compiled.Contains(Path.Combine(common, name)))
            .ToArray();

        Assert.True(
            unexpected.Length == 0,
            "Unused migrated helpers compiled into the legacy assembly: "
            + string.Join(", ", unexpected));
    }
}
