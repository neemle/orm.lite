using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class IntegrationHostRuntimeTests
{
    [Fact(DisplayName = "when ORMLITE_EXPECT_DOTNET names a .NET version, the Integration test host runs on that "
        + "major, and the SQLite engine answers in it")]
    public async Task The_engine_runs_in_a_host_on_the_runtime_the_leg_names()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1";
        Assert.Equal(1L, await command.ExecuteScalarAsync());

        var expected = Environment.GetEnvironmentVariable("ORMLITE_EXPECT_DOTNET") ?? "";
        if (expected.Length == 0) return;

        var major = expected.Split('.')[0];
        var actual = Environment.Version.Major.ToString(CultureInfo.InvariantCulture);

        Assert.True(actual.Equals(major, StringComparison.Ordinal),
            $"the leg names .NET {expected} but the test host runs on {RuntimeInformation.FrameworkDescription}");
    }
}
