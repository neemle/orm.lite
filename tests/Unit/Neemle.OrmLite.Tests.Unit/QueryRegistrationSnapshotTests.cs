using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class QueryRegistrationSnapshotTests(ITestOutputHelper output)
{
    private const string Table = "snapshot_query_table";
    private const string View = "snapshot_query_view";
    private const int Queries = 20000;

    private sealed class Entry
    {
        public int Id { get; set; }
    }

    [Fact(DisplayName = "ORML-369 a query never mixes the table, column, soft delete, descriptor or view guard of two registrations")]
    public async Task Query_reads_one_registration()
    {
        var plain = EntityDescriptor.Of(typeof(Entry).FullName!, Table, false)
            .Property(nameof(Entry.Id), "table_id", ColumnType.Int32, false, false)
            .Property("DeletedAt", "table_deleted_at", ColumnType.Timestamp, true, false)
            .Discriminator("table_kind", "row")
            .SoftDelete("DeletedAt", "table_deleted_at", "snapshot_query_token");
        var materialized = EntityDescriptor.Of(typeof(Entry).FullName!, View, false)
            .Property(nameof(Entry.Id), "view_id", ColumnType.Int32, false, false)
            .MaterializedView();
        Action registerPlain = () => OrmMeta.Register<Entry>(plain);
        Action registerMaterialized = () => OrmMeta.Register<Entry>(materialized);
        await using var db = new OrmContext(new RecordingDataSource(), PostgresProvider.Instance);
        string Delete() => new Query<Entry>(db, static _ => new Entry()).Where(e => e.Id == 1).CompileDelete().Text;

        registerMaterialized();
        var refusal = Assert.Throws<InvalidOperationException>(() => Delete()).Message;
        registerPlain();
        var written = Delete();
        Assert.Contains(Table, written, StringComparison.Ordinal);
        Assert.Contains("table_id", written, StringComparison.Ordinal);
        Assert.Contains("table_deleted_at", written, StringComparison.Ordinal);
        Assert.Contains("table_kind", written, StringComparison.Ordinal);

        var mixed = new HashSet<string>();
        var compiled = 0;
        var refused = 0;
        var splitReads = 0;
        using var started = new ManualResetEventSlim();
        using var stop = new CancellationTokenSource();
        var writer = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                registerMaterialized();
                registerPlain();
                started.Set();
            }
        }) { IsBackground = true };
        writer.Start();
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(60)));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (compiled + refused < Queries
                || ((compiled == 0 || refused == 0 || splitReads == 0) && watch.Elapsed < TimeSpan.FromSeconds(60)))
            {
                try
                {
                    var text = Delete();
                    compiled++;
                    if (text != written) mixed.Add(text);
                }
                catch (InvalidOperationException error)
                {
                    refused++;
                    if (error.Message != refusal) mixed.Add(error.Message);
                }

                if (SeparateLookupsDisagree()) splitReads++;
            }
        }
        finally
        {
            stop.Cancel();
            writer.Join();
            registerMaterialized();
        }

        output.WriteLine($"ORML-369: {compiled} queries compiled, {refused} refused, {mixed.Count} mixed results; "
            + $"separate lookups mixed two registrations {splitReads} times");
        Assert.Empty(mixed);
        Assert.True(compiled > 0 && refused > 0);
        Assert.True(splitReads > 0);
    }

    private static bool SeparateLookupsDisagree()
    {
        var table = OrmMeta.Get(typeof(Entry)).Table;
        var descriptor = OrmMeta.ReadDescriptor(typeof(Entry))!;
        var view = OrmMeta.IsView(typeof(Entry));
        return view != (table == View) || view != descriptor.IsView;
    }
}
