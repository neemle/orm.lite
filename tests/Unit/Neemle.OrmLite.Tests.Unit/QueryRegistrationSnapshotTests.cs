using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class QueryRegistrationSnapshotTests
{
    private const string Table = "snapshot_query_table";
    private const string View = "snapshot_query_view";

    private sealed class Entry
    {
        public int Id { get; set; }
    }

    [Fact(DisplayName = "ORML-369 a query never pairs the table of one registration with the view guard of another")]
    public async Task Query_reads_one_registration()
    {
        var descriptor = EntityDescriptor.Of(typeof(Entry).FullName!, View, false)
            .Property(nameof(Entry.Id), "id", ColumnType.Int32, false, false)
            .View();
        Action table = () => OrmMeta.Register<Entry>(Table, static _ => "id", new[] { "id" });
        Action view = () => OrmMeta.Register<Entry>(descriptor);
        await using var db = new OrmContext(new RecordingDataSource(), PostgresProvider.Instance);
        var torn = new HashSet<string>();
        var written = false;
        var refused = false;
        table();
        using var stop = new CancellationTokenSource();
        var writer = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                view();
                table();
            }
        }) { IsBackground = true };
        writer.Start();
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20000 || (!(written && refused) && watch.Elapsed < TimeSpan.FromSeconds(60)); i++)
            {
                try
                {
                    var text = new Query<Entry>(db, static _ => new Entry()).Where(e => e.Id == 1).CompileDelete().Text;
                    written = true;
                    if (!text.Contains(Table, StringComparison.Ordinal)) torn.Add(text);
                }
                catch (InvalidOperationException refusal)
                {
                    refused = true;
                    if (!refusal.Message.Contains(View, StringComparison.Ordinal)) torn.Add(refusal.Message);
                }
            }
        }
        finally
        {
            stop.Cancel();
            writer.Join();
        }

        Assert.Empty(torn);
        Assert.True(written && refused);
    }
}
