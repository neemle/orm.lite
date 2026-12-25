using Xunit;

namespace Neemle.OrmLite.Tests.ScalarConversion;

internal static partial class ScalarRaw
{
    internal static void Speaks(Exception error, string asked, string source)
    {
        Assert.StartsWith("ScalarAsync<" + asked + ">", error.Message);
        Assert.Contains(source, error.Message);
        Assert.Null(error.InnerException);
    }

    internal static void KeepsQuiet(Exception error, string stored)
    {
        Assert.DoesNotContain(stored, error.Message);
        Assert.Null(error.InnerException);
    }
}
