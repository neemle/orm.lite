// Provenance (ORML-290, FULL, round 1): reviewer-authored, placed unchanged except this header. Admitted FAILS of an INTRODUCED
// defect (finding L7): DEV fixes the implementation, never this test, and re-runs it to a pass.
using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// MAJOR | INTRODUCED: the newly accepted cancellation token stops at reader
// creation; cancellation between rows is ignored.
// Source: src/Runtime/StatementExecutor.cs:54.
// Fix: await r.ReadAsync(ct).
public sealed class L7RowCancellationTests
{
    public static IEnumerable<object[]> Cases()
    {
        foreach (var engine in new[] { "postgres", "sqlite" })
        foreach (var where in engine == "sqlite"
                     ? new[] { "context" }
                     : new[] { "context", "unit" })
        foreach (var compiled in new[] { false, true })
        foreach (var write in new[] { false, true })
            yield return new object[] { engine, where, compiled, write };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Cancellation_after_the_first_mapping_reaches_the_next_read(
        string engine, string where, bool compiled, bool write)
    {
        ISqlProvider provider = engine == "sqlite"
            ? SqliteProvider.Instance
            : PostgresProvider.Instance;
        await using var open = await OpenTarget.OpenAsync(where, provider);

        using var table = new DataTable();
        table.Columns.Add("id", typeof(long));
        table.Rows.Add(1L);
        table.Rows.Add(2L);
        open.Store.Answer(table);

        Node tree = write
            ? new Delete(
                new TableRef("statement_items"),
                Returning: new Returning([new ColumnRef("id")]))
            : new Select(
                [new ColumnRef("id")], new TableRef("statement_items"));

        using var cancellation = new CancellationTokenSource();
        var mapped = 0;

        long Map(DbDataReader reader)
        {
            var value = reader.GetInt64(0);
            mapped++;
            if (mapped == 1)
                cancellation.Cancel();
            return value;
        }

        var error = await Record.ExceptionAsync(async () =>
        {
            if (compiled)
            {
                var statement = StatementCompiler.Compile(
                    tree, provider,
                    write ? StatementKind.Write : StatementKind.Read);
                await open.Target.RowsAsync(statement, Map, cancellation.Token);
            }
            else
            {
                await open.Target.RowsAsync(tree, Map, cancellation.Token);
            }
        });

        // Reader creation already received the correct token on HEAD.
        Assert.Equal(
            cancellation.Token, Assert.Single(open.Store.Commands).Token);

        var canceled = Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(1, mapped);
    }
}
