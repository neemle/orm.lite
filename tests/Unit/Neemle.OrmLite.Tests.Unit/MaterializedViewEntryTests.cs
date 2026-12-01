// ORML-126 (TL delta review, M1): the table and the materialized kind of a view type come from ONE registration. A reader
// that looks the two up separately can pair the table of one registration with the kind of another while the type is
// registered again, so Query.AsView and MaterializedViews.RefreshMaterializedViewAsync read both through one OrmMeta read.
// The stress cases register one view type again and again, plain (table "entry_plain") and materialized ("entry_snapshot"),
// while the reader runs; a correct reader sees only the two consistent pairs, so they cannot fail on correct code.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class MaterializedViewEntryTests
{
    private const string Plain = "entry_plain";
    private const string Snapshot = "entry_snapshot";

    private sealed class EntrySource
    {
        public int Id { get; set; }
    }

    private sealed class EntryView
    {
        public int Id { get; set; }
    }

    private sealed class EntryUnregistered
    {
        public int Id { get; set; }
    }

    private static void RegisterSource() =>
        OrmMeta.Register<EntrySource>("entry_source", static _ => "id", new[] { "id" });

    private static Action RegisterPlain() =>
        () => OrmMeta.Register<EntryView>(Plain, static _ => "id", new[] { "id" });

    private static Action RegisterSnapshot()
    {
        var descriptor = EntityDescriptor.Of(typeof(EntryView).FullName!, Snapshot, false)
            .Property(nameof(EntryView.Id), "id", ColumnType.Int32, false, false)
            .MaterializedView();
        return () => OrmMeta.Register<EntryView>(descriptor);
    }

    [Fact(DisplayName = "AsView and a refresh follow the last registration of the view type")]
    public async Task Both_readers_follow_the_last_registration()
    {
        RegisterSource();
        var builder = new MigrationBuilder(PostgresProvider.Instance);
        var source = new RecordingDataSource();
        await using var db = new OrmContext(source, PostgresProvider.Instance);

        RegisterSnapshot()();
        var snapshot = builder.From<EntrySource>().AsView<EntryView>(c => c.Column(v => v.Id, s => s.Id));
        await db.RefreshMaterializedViewAsync<EntryView>();
        RegisterPlain()();
        var plain = builder.From<EntrySource>().AsView<EntryView>(c => c.Column(v => v.Id, s => s.Id));
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.RefreshMaterializedViewAsync<EntryView>());

        Assert.Equal((Snapshot, true), (snapshot.View, snapshot.Materialized));
        Assert.Equal((Plain, false), (plain.View, plain.Materialized));
        Assert.Equal(["REFRESH MATERIALIZED VIEW \"" + Snapshot + "\""], source.Executed);
        Assert.Contains("'" + Plain + "' is not a materialized view", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a refresh of an unregistered type is refused before a connection opens")]
    public async Task Refresh_refuses_an_unregistered_type()
    {
        var source = new RecordingDataSource();
        await using var db = new OrmContext(source, PostgresProvider.Instance);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.RefreshMaterializedViewAsync<EntryUnregistered>());

        Assert.Contains(typeof(EntryUnregistered).FullName!, error.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.Opened);
    }

    [Fact(DisplayName = "AsView never pairs the table of one registration with the kind of another")]
    public void AsView_reads_one_registration()
    {
        RegisterSource();
        var builder = new MigrationBuilder(PostgresProvider.Instance);
        var torn = new List<string>();
        var seen = new HashSet<string>();

        Stress(iterations: 4000, () =>
        {
            var definition = builder.From<EntrySource>().AsView<EntryView>(c => c.Column(v => v.Id, s => s.Id));
            seen.Add(definition.View);
            if (definition.Materialized != (definition.View == Snapshot))
                torn.Add(definition.View + " Materialized=" + definition.Materialized);
        });

        Assert.Empty(torn.Distinct());
        Assert.Equal([Plain, Snapshot], seen.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact(DisplayName = "RefreshMaterializedViewAsync never pairs the table of one registration with the kind of another")]
    public async Task Refresh_reads_one_registration()
    {
        var source = new RecordingDataSource();
        await using var db = new OrmContext(source, PostgresProvider.Instance);
        var refused = new HashSet<string>();
        var torn = new List<string>();

        await StressAsync(iterations: 60000, async () =>
        {
            try
            {
                await db.RefreshMaterializedViewAsync<EntryView>();
            }
            catch (InvalidOperationException e)
            {
                // The ordinary registration is refused under its own table name; the materialized one is never refused.
                refused.Add(e.Message);
            }
        });

        foreach (var message in refused)
            if (!message.StartsWith("'" + Plain + "' is not a materialized view", StringComparison.Ordinal))
                torn.Add(message);
        foreach (var statement in source.Executed.Distinct())
            if (statement != "REFRESH MATERIALIZED VIEW \"" + Snapshot + "\"")
                torn.Add(statement);

        Assert.Empty(torn);
        Assert.NotEmpty(refused);
        Assert.NotEmpty(source.Executed);
    }

    // Runs the reader while a writer thread registers the view type again, plain and materialized in turn, without a pause.
    private static void Stress(int iterations, Action read) =>
        StressAsync(iterations, () =>
        {
            read();
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();

    private static async Task StressAsync(int iterations, Func<Task> read)
    {
        var plain = RegisterPlain();
        var snapshot = RegisterSnapshot();
        plain();
        using var stop = new CancellationTokenSource();
        var writer = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                snapshot();
                plain();
            }
        }) { IsBackground = true };
        writer.Start();
        try
        {
            for (var i = 0; i < iterations; i++) await read();
        }
        finally
        {
            stop.Cancel();
            writer.Join();
        }
    }
}
