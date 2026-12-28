using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.DataLiterals;

public sealed class IntegrationLocalZoneInForceTests
{
    private static readonly string[] UtcNames = ["", "UTC", "Etc/UTC", "GMT", "Z"];

    [Fact(DisplayName = "the zone the TZ variable names is the local zone of the Integration test host and of the "
        + "SQLite engine in it: both convert a local moment to the same UTC instant")]
    public async Task The_engine_and_the_test_host_read_the_same_local_zone()
    {
        var declared = Environment.GetEnvironmentVariable("TZ") ?? "";
        var moments = new[]
        {
            new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Local),
            new DateTime(2024, 7, 2, 10, 0, 0, DateTimeKind.Local),
        };

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        foreach (var moment in moments)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT unixepoch($moment, 'utc') - unixepoch($moment)";
            command.Parameters.AddWithValue("$moment", moment.ToString("yyyy-MM-dd HH:mm:ss",
                System.Globalization.CultureInfo.InvariantCulture));

            var shift = Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);

            Assert.Equal(-(long)TimeZoneInfo.Local.GetUtcOffset(moment).TotalSeconds, shift);
        }

        if (!UtcNames.Contains(declared))
            Assert.Contains(moments, moment => TimeZoneInfo.Local.GetUtcOffset(moment) != TimeSpan.Zero);
    }
}
