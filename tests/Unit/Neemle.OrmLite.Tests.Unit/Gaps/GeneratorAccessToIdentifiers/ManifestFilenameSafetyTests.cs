using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

public sealed class ManifestFilenameSafetyTests
{
    [Fact]
    public async Task Missing_provider_segment_does_not_break_analysis()
    {
        var compilation = Slice.Compilation("""
            public static class Use
            {
                public static void Run() { }
            }
            """);

        var diagnostics = await Slice.Analyze(
            new CapabilityAnalyzer(),
            compilation,
            [
                Slice.Text("ormlite.capabilities.txt", ""),
                Slice.Manifest("review"),
            ],
            [("OrmLiteProviders", "review")]);

        Assert.Empty(diagnostics);
    }
}
