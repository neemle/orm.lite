using System.Transactions;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockAmbientScopeTests(ITestOutputHelper output)
{
    private const string Version = "0100_scoped_items";

    private const string Table = "SELECT count(*) FROM information_schema.tables WHERE table_name = 'scoped_items'";

    private static readonly TimeSpan WhileHeld = TimeSpan.FromSeconds(2);

    private static OrmSchema Notes(bool added)
    {
        var notes = EntityDescriptor.Of("Note", "notes", true).Property("Id", "id", ColumnType.Text, false, true);
        if (added) notes.Property("Body", "body", ColumnType.Text, true, false);
        return OrmSchema.Of("it_run_lock_scope", notes);
    }

    private static async Task MigrateAsync(string database, params MigrationContribution[] contributions)
    {
        await using var source = NpgsqlDataSource.Create(database);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, contributions, guard.Token);
    }

    private static async Task InAmbientScopeAsync(Func<Task> work)
    {
        using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
        await work();
    }

    private async Task<string> WhileTheRunLockIsHeldAsync(string database, Func<Task> work)
    {
        await using var holder = new NpgsqlConnection(database);
        await holder.OpenAsync();
        await using var take = new NpgsqlCommand("SELECT pg_advisory_lock(727274)", holder);
        await take.ExecuteNonQueryAsync();

        var run = InAmbientScopeAsync(work);
        await Task.WhenAny(run, Task.Delay(WhileHeld));
        var waited = run.IsCompleted ? "ended" : "waited";
        await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(727274)", holder);
        await release.ExecuteNonQueryAsync();
        var failure = await Record.ExceptionAsync(() => run);

        var measured = $"{waited} | {Outcome(failure)}";
        output.WriteLine($"MEASURED {measured}");
        return measured;
    }

    private static string Outcome(Exception? failure)
    {
        var text = "completed";
        if (failure is null) return text;
        text = "";
        for (var error = failure; error is not null; error = error.InnerException)
            text += $"{error.GetType().Name}: {error.Message} / ";
        return text;
    }

    [SkippableFact(DisplayName = "a runner with nothing to apply, inside an ambient transaction, waits for a held run lock and completes")]
    public async Task A_scoped_runner_waits_for_the_run_lock()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        var database = scratch.PostgresConnection;
        await MigrateAsync(database);

        var measured = await WhileTheRunLockIsHeldAsync(database, () => MigrateAsync(database));

        Assert.Equal("waited | completed", measured);
    }

    [SkippableFact(DisplayName = "a schema diff apply inside an ambient transaction waits for a held run lock and completes")]
    public async Task A_scoped_fixture_run_waits_for_the_run_lock()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.Db.MigrateAsync(Notes(added: false).Contributions());
        var model = Notes(added: true);
        var report = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model);
        var artifact = SchemaDiff.Emit(report, new("9800_development_sync_000001", "OrmLite.Development", "DevelopmentSync"));

        var measured = await WhileTheRunLockIsHeldAsync(scratch.PostgresConnection, () =>
            SchemaDiffFixtureRunner.RunAsync(scratch.Db, new(artifact, SchemaDiffFixtureMode.UpgradeObserved,
                new(artifact.ReviewDigest, "development"), new(model, []))));

        Assert.Equal("waited | completed", measured);
    }

    [SkippableFact(DisplayName = "a revert inside an ambient transaction waits for a held run lock and completes")]
    public async Task A_scoped_revert_waits_for_the_run_lock()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        var database = scratch.PostgresConnection;
        var applied = MigrationContribution.Of(Version, Reversibility.Reversible,
            [new CreateTable("scoped_items", [new ColumnDef("id", new TypeRef(ColumnType.Text), false, true)])]);
        await MigrateAsync(database, applied);

        var measured = await WhileTheRunLockIsHeldAsync(database, async () =>
        {
            await using var source = NpgsqlDataSource.Create(database);
            using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await MigrationRunner.RevertAsync(source, PostgresProvider.Instance, applied, guard.Token);
        });

        Assert.Equal("waited | completed", measured);
        Assert.Equal("0", await scratch.ScalarAsync(Table));
    }

    [SkippableFact(DisplayName = "a runner inside an ambient transaction applies a pending migration outside it, so disposing the scope keeps the table")]
    public async Task A_scoped_runner_applies_outside_the_scope()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        var database = scratch.PostgresConnection;
        var pending = MigrationContribution.Of(Version, Reversibility.Irreversible,
            [new RawSql("postgres", "CREATE TABLE scoped_items (id int)")]);

        var failure = await Record.ExceptionAsync(() => InAmbientScopeAsync(() => MigrateAsync(database, pending)));

        var tables = await scratch.ScalarAsync(Table);
        output.WriteLine($"MEASURED {Outcome(failure)} | tables after the scope was disposed: {tables}");
        Assert.Equal("completed | 1", $"{Outcome(failure)} | {tables}");
    }
}
