// §803 reviewer test of ORML-591 (new FULL pass after the point 13 redesign, round 1), admitted as written; the only
// edit is this header.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockElapsedTimeoutTests
{
    [SkippableFact]
    public async Task One_day_lock_timeout_means_86400000_elapsed_milliseconds()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

        await using var holder =
            new NpgsqlConnection(scratch.PostgresConnection);

        await holder.OpenAsync();

        await using (var take = new NpgsqlCommand(
            "SELECT pg_catalog.pg_try_advisory_lock(727274)",
            holder))
        {
            Assert.True(Assert.IsType<bool>(
                await take.ExecuteScalarAsync()));
        }

        DateTime utc;

        await using (var now = new NpgsqlCommand(
            """
            SELECT pg_catalog.clock_timestamp()
                AT TIME ZONE 'UTC'
            """,
            holder))
        {
            utc = Assert.IsType<DateTime>(
                await now.ExecuteScalarAsync());
        }

        // Standard time is UTC-12. Arrange a forward transition
        // five seconds after the server time just observed.
        var transition = utc.AddHours(-12).AddSeconds(5);
        var day = transition.DayOfYear - 1;

        // Keep the year-end variant aligned to whole minutes.
        var yearEnd = day >= 363;
        var daylight = yearEnd ? "11:59:00" : "11:59:50";
        var endDay = yearEnd ? 90 : day + 2;
        var calendarSeconds = yearEnd ? 60 : 10;

        var zone = FormattableString.Invariant(
            $"STD12DST-{daylight},{day}/{transition:HH':'mm':'ss},{endDay}/0");

        var settings = new NpgsqlConnectionStringBuilder(
            scratch.PostgresConnection)
        {
            Options = $"-c lock_timeout=1d -c timezone={zone}",
            CommandTimeout = calendarSeconds + 15
        };

        await using var source =
            NpgsqlDataSource.Create(settings.ConnectionString);

        // Establish both properties independently of the runner:
        // the configured timeout is a full elapsed day, while
        // timestamp plus one calendar day is much shorter.
        await using (var control = await source.OpenConnectionAsync())
        {
            await using var check = new NpgsqlCommand(
                """
                WITH observed AS (
                    SELECT pg_catalog.clock_timestamp() AS t
                )
                SELECT
                    (
                        SELECT setting::pg_catalog.int4
                        FROM pg_catalog.pg_settings
                        WHERE name = 'lock_timeout'
                    ),
                    extract(epoch from (
                        (t + '1 day'::pg_catalog.interval) - t
                    ))::pg_catalog.int4,
                    pg_catalog.current_setting('lock_timeout')
                FROM observed
                """,
                control);

            await using var reader = await check.ExecuteReaderAsync();

            Assert.True(await reader.ReadAsync());
            Assert.Equal(86400000, reader.GetInt32(0));
            Assert.Equal(calendarSeconds, reader.GetInt32(1));
            Assert.Equal("1d", reader.GetString(2));
        }

        var run = MigrationRunner.RunAsync(
            source,
            PostgresProvider.Instance,
            Array.Empty<MigrationContribution>());

        async Task ReleaseAfterCalendarDeadlineAsync()
        {
            await Task.Delay(
                TimeSpan.FromSeconds(calendarSeconds + 2));

            await using var release = new NpgsqlCommand(
                "SELECT pg_catalog.pg_advisory_unlock(727274)",
                holder);

            Assert.True(Assert.IsType<bool>(
                await release.ExecuteScalarAsync()));
        }

        await Task.WhenAll(
            run,
            ReleaseAfterCalendarDeadlineAsync());
    }
}
