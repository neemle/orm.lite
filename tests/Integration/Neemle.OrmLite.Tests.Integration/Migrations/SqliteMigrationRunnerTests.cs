using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// The runner's other paths with options, on a real SQLite file: ApplyAsync, a revert under written and derived limits,
// and the refusals that come before any unit. The provider is the real one, wrapped where a test needs it to state less.
public sealed class SqliteMigrationRunnerTests
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private static OrmLiteOptions Options(string path) =>
        new() { Provider = "sqlite", ConnectionString = "Data Source=" + path };

    private static DbDataSource Source(string path) =>
        SqliteProviderFactory.Instance.CreateDataSource(Options(path), DbLaneKind.Request);

    private static ISqlProvider Provider(string path) =>
        SqliteProviderFactory.Instance.CreateProvider(Options(path));

    private static async Task<long> CountAsync(string path, string sql)
    {
        await using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await connection.OpenAsync();
        return await MigrationRuns.ScalarAsync(connection, sql);
    }

    private static Node[] CreatesTable(string name) =>
        [new CreateTable(name, [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)])];

    [Fact(DisplayName = "ApplyAsync runs its operations in an ordinary unit: the table exists and no history row is written")]
    public async Task ApplyAsync_declares_nothing()
    {
        using var files = new SqliteFiles();
        var path = files.Path("apply.db");

        await MigrationRunner.ApplyAsync(Source(path), Provider(path), CreatesTable("applied"));

        Assert.Equal(1, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'applied'"));
    }

    [Fact(DisplayName = "a revert is a unit under the limits its written Down declares: the table goes and the history row with it")]
    public async Task A_written_down_runs_under_its_limits()
    {
        using var files = new SqliteFiles();
        var path = files.Path("down.db");
        var contribution = MigrationContribution.Of(
            "0100_made", Reversibility.Reversible, CreatesTable("made"),
            down: b => b.LockTimeout(OneSecond).StatementTimeout(TimeSpan.FromSeconds(5)).DropTable("made"));
        await MigrationRunner.RunAsync(Source(path), Provider(path), [contribution]);

        await MigrationRunner.RevertAsync(Source(path), Provider(path), contribution);

        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM schema_migrations WHERE version = '0100_made'"));
    }

    [Fact(DisplayName = "a derived Down runs under the limits of the Up it undoes, and a lock held past them fails the revert and leaves the table")]
    public async Task A_derived_down_runs_under_the_limits_of_its_up()
    {
        using var files = new SqliteFiles();
        var path = files.Path("derived.db");
        var contribution = MigrationContribution.Of(
            "0100_made", Reversibility.Reversible, CreatesTable("made"), options: new MigrationOptions(LockTimeout: OneSecond));
        await MigrationRunner.RunAsync(Source(path), Provider(path), [contribution]);
        await using var holder = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await holder.OpenAsync();
        await SqliteFiles.ExecAsync(holder, "BEGIN IMMEDIATE");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RevertAsync(Source(path), Provider(path), contribution));
        clock.Stop();
        await SqliteFiles.ExecAsync(holder, "ROLLBACK");

        Assert.IsType<SqliteException>(refusal);
        MigrationRuns.AssertCutAt(clock.Elapsed, OneSecond);
        Assert.Equal(1, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
        Assert.Equal(1, await CountAsync(path, "SELECT count(*) FROM schema_migrations WHERE version = '0100_made'"));
    }

    [Fact(DisplayName = "a migration with no Down whose operations have no inverse is refused when it is reverted")]
    public async Task A_revert_with_no_inverse_is_refused()
    {
        using var files = new SqliteFiles();
        var path = files.Path("noinverse.db");
        var contribution = MigrationContribution.Of("0100_raw", Reversibility.Reversible, [new RawSql(null, "SELECT 1")]);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RevertAsync(Source(path), Provider(path), contribution));

        Assert.Contains("none can be derived", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a provider that states no support refuses a migration that declares options by name, and applies one that declares none")]
    public async Task A_provider_without_the_capability_refuses()
    {
        using var files = new SqliteFiles();
        var path = files.Path("none.db");
        var provider = new Wrapped(Provider(path), Support.None);
        var declares = MigrationRuns.Plan("0100_declares", "sqlite", new MigrationOptions(LockTimeout: OneSecond), "CREATE TABLE refused (x INTEGER)");

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.RunAsync(Source(path), provider, [declares]));
        await MigrationRunner.RunAsync(Source(path), provider, [MigrationRuns.Plan("0200_plain", "sqlite", null, "CREATE TABLE kept (x INTEGER)")]);

        Assert.Equal(Capability.MigrationTimeouts, refusal.Capability);
        Assert.Contains("0100_declares", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'refused'"));
        Assert.Equal(1, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'kept'"));
    }

    [Fact(DisplayName = "a provider that states a level and does not implement the hook refuses by name, and nothing is applied")]
    public async Task A_provider_without_the_hook_refuses()
    {
        using var files = new SqliteFiles();
        var path = files.Path("hookless.db");
        var provider = new Wrapped(Provider(path), Support.Emulated);
        var declares = MigrationRuns.Plan("0100_declares", "sqlite", new MigrationOptions(LockTimeout: OneSecond), "CREATE TABLE refused (x INTEGER)");

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.RunAsync(Source(path), provider, [declares]));

        Assert.Equal(Capability.MigrationTimeouts, refusal.Capability);
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'refused'"));
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM schema_migrations WHERE version = '0100_declares'"));
    }

    public static TheoryData<TimeSpan> Unholdable => new()
    {
        TimeSpan.Zero,
        TimeSpan.FromSeconds(-1),
        MigrationOptions.Longest + TimeSpan.FromTicks(1),
    };

    [Theory(DisplayName = "options the engines cannot hold are refused by name with the migration's version before any unit of the run executes")]
    [MemberData(nameof(Unholdable))]
    public async Task Invalid_options_are_refused_before_any_unit(TimeSpan value)
    {
        using var files = new SqliteFiles();
        var path = files.Path("invalid.db");
        var plain = MigrationRuns.Plan("0200_bad", "sqlite", null, "CREATE TABLE refused (x INTEGER)");
        var corrupt = plain with { Plan = provider => (plain.Nodes!(provider), new MigrationOptions(StatementTimeout: value)) };

        var refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MigrationRunner.RunAsync(
            Source(path), Provider(path), [MigrationRuns.Plan("0100_ok", "sqlite", null, "CREATE TABLE earlier (x INTEGER)"), corrupt]));

        Assert.Equal("StatementTimeout", refusal.ParamName);
        Assert.Contains("migration 0200_bad", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'earlier'"));
    }

    private sealed class DeclaresZero : Migration
    {
        public override void Up(MigrationBuilder builder) =>
            builder.LockTimeout(TimeSpan.Zero).CreateTable("refused", t => t.Column("id", ColumnType.Uuid, false, true));
    }

    [Fact(DisplayName = "a migration class whose Up declares a zero limit is refused by name when the runner reads it, before any unit runs")]
    public async Task A_zero_limit_in_up_is_refused_by_name()
    {
        using var files = new SqliteFiles();
        var path = files.Path("zero.db");
        var contribution = MigrationContribution.For<DeclaresZero>("0100_zero", Reversibility.Reversible, overridesDown: false);

        var refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => MigrationRunner.RunAsync(Source(path), Provider(path), [contribution]));

        Assert.Equal("LockTimeout", refusal.ParamName);
        Assert.Contains("migration 0100_zero: LockTimeout", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'refused'"));
    }

    [Fact(DisplayName = "a written Down that declares a zero limit is refused by name, with the migration's version, when it is reverted")]
    public async Task A_zero_limit_in_a_written_down_is_refused_by_name()
    {
        using var files = new SqliteFiles();
        var path = files.Path("zero-down.db");
        var contribution = MigrationContribution.Of(
            "0100_made", Reversibility.Reversible, CreatesTable("made"), down: b => b.StatementTimeout(TimeSpan.Zero).DropTable("made"));
        await MigrationRunner.RunAsync(Source(path), Provider(path), [contribution]);

        var refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => MigrationRunner.RevertAsync(Source(path), Provider(path), contribution));

        Assert.Equal("StatementTimeout", refusal.ParamName);
        Assert.Contains("migration 0100_made: StatementTimeout", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
    }

    [Fact(DisplayName = "a contribution with neither a Down nor operations still says it has no Down when it is reverted")]
    public async Task A_bare_contribution_has_no_down()
    {
        using var files = new SqliteFiles();
        var path = files.Path("bare.db");
        var bare = new MigrationContribution("0100_bare", Reversibility.Reversible, _ => ["SELECT 1"], null);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RevertAsync(Source(path), Provider(path), bare));

        Assert.Contains("migration 0100_bare has no Down.", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a generated contribution still gives its operations to whoever reads Nodes, the options aside")]
    public void A_generated_contribution_gives_its_nodes()
    {
        using var files = new SqliteFiles();
        var path = files.Path("nodes.db");
        var contribution = MigrationContribution.For<Declares>("0100_generated", Reversibility.Reversible, overridesDown: false);

        Assert.IsType<CreateTable>(Assert.Single(contribution.Nodes!(Provider(path))));
    }

    public static TheoryData<ArgumentOutOfRangeException> NotOptionRefusals => new()
    {
        new ArgumentOutOfRangeException("other", TimeSpan.Zero, "raised by the migration itself"),
        new ArgumentOutOfRangeException("LockTimeout", 0, "raised by the migration itself"),
    };

    [Theory(DisplayName = "a range error the migration raises for something else reaches the caller as it was raised")]
    [MemberData(nameof(NotOptionRefusals))]
    public async Task Other_range_errors_pass_through(ArgumentOutOfRangeException raised)
    {
        using var files = new SqliteFiles();
        var path = files.Path("other.db");
        var contribution = MigrationRuns.Plan("0100_a", "sqlite", null, "CREATE TABLE a (x INTEGER)") with
        {
            Plan = _ => throw raised,
        };

        var caught = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => MigrationRunner.RunAsync(Source(path), Provider(path), [contribution]));

        Assert.Same(raised, caught);
    }

    private sealed class Declares : Migration
    {
        public override void Up(MigrationBuilder builder) =>
            builder.LockTimeout(OneSecond).StatementTimeout(TimeSpan.FromSeconds(5))
                .CreateTable("generated", t => t.Column("id", ColumnType.Uuid, false, true));
    }

    [Fact(DisplayName = "a migration class that declares limits in Up runs under them, and its derived Down runs under the same")]
    public async Task A_migration_class_declares_and_its_down_is_derived()
    {
        using var files = new SqliteFiles();
        var path = files.Path("generated.db");
        var contribution = MigrationContribution.For<Declares>("0100_generated", Reversibility.Reversible, overridesDown: true);

        await MigrationRunner.RunAsync(Source(path), Provider(path), [contribution]);
        Assert.Equal(1, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'generated'"));
        await using var holder = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await holder.OpenAsync();
        await SqliteFiles.ExecAsync(holder, "BEGIN IMMEDIATE");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RevertAsync(Source(path), Provider(path), contribution));
        clock.Stop();
        await SqliteFiles.ExecAsync(holder, "ROLLBACK");

        Assert.IsType<SqliteException>(refusal);
        MigrationRuns.AssertCutAt(clock.Elapsed, OneSecond);
        await MigrationRunner.RevertAsync(Source(path), Provider(path), contribution);
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'generated'"));
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM schema_migrations WHERE version = '0100_generated'"));
    }

    // The real provider, answering a different level for MigrationTimeouts and leaving the migration hook to the
    // interface's default, as a provider that wraps another and forwards nothing new does.
    private sealed class Wrapped(ISqlProvider inner, Support level) : ISqlProvider
    {
        public string Id => inner.Id;

        public CapabilitySet Capabilities => inner.Capabilities.With(Capability.MigrationTimeouts, level);

        public IMigrationPlanner? Planner => inner.Planner;

        public ISerializer CreateSerializer() => inner.CreateSerializer();

        public Node Lower(Node tree) => inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            inner.StampActorAsync(connection, actor, ct);

        public ValueTask<ProviderTransaction> BeginTransactionAsync(
            DbConnection connection, DbDataSource source, CancellationToken ct = default) =>
            inner.BeginTransactionAsync(connection, source, ct);

        public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default) =>
            inner.EnterWriteAsync(source, ct);
    }
}
