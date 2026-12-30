using Xunit;

namespace Neemle.OrmLite.Tests.Unit.OrmLiteGolden;

// The other side of the capture refusal: the generation of the pinned fixtures as they stand is accepted. No CI step
// runs scripts/GoldenCapture.cs, so without this a refusal of good output would only show at the next capture.
public sealed class GoldenCaptureRefusalTests
{
    [Fact]
    public void Generation_of_the_pinned_fixtures_is_not_refused()
    {
        var root = RuntimeSources.LibraryRoot();

        Assert.Null(GoldenSources.CaptureRefusal(root, GoldenSources.Generate(root)));
    }
}
