using System.Globalization;
using System.Runtime.InteropServices;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class UnitHostRuntimeTests
{
    [Fact(DisplayName = "when ORMLITE_EXPECT_DOTNET names a .NET version, the Unit test host runs on that major")]
    public void The_test_host_runs_on_the_runtime_the_leg_names()
    {
        var expected = Environment.GetEnvironmentVariable("ORMLITE_EXPECT_DOTNET") ?? "";
        if (expected.Length == 0) return;

        var major = expected.Split('.')[0];
        var actual = Environment.Version.Major.ToString(CultureInfo.InvariantCulture);

        Assert.True(actual.Equals(major, StringComparison.Ordinal),
            $"the leg names .NET {expected} but the test host runs on {RuntimeInformation.FrameworkDescription}");
    }
}
