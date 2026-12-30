// §803 FULL, ORML-335, round 1 (fifth pass). Reviewer source, unchanged but for this header.
using System;
using System.IO;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.OrmLiteGolden;

public sealed class MissingFixtureRefusalReviewTests
{
    [Fact]
    public void Missing_fixture_directories_return_a_refusal()
    {
        var root = RuntimeSources.Of("Runtime.csproj");
        var generated = Array.Empty<(string Name, string Text)>();

        var exception = Record.Exception(
            () => Assert.NotNull(GoldenSources.CaptureRefusal(root, generated)));

        Assert.Null(exception);
    }
}
