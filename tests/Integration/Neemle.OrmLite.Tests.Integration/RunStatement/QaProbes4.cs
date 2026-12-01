using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Model;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// QA SCRATCH (never committed): Query<T> compile statements of the soft-delete, variant, composite-key and JSON entities run
// through the executor and give what the Query<T> terminals give.
public abstract class QaQueryRuns<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    private static async Task<(string, bool)> RunAsync(OrmContext db, string label, Statement s)
    {
        var o = await Q.TryAsync(() => s.Kind == StatementKind.Write ? db.ExecuteAsync(s) : db.RowsAsync(s, r => r.FieldCount));
        Q.Log($"QUERYRUN {label}: {o.Outcome.Split(':')[0]}  [{s.Text.Replace("\n", " ")[..Math.Min(150, s.Text.Length)]}]");
        return (o.Outcome, o.Outcome == "RAN");
    }

    [SkippableFact(DisplayName = "QA soft delete delete purge restore through the executor")]
    public async Task Soft_delete()
    {
        var db = Db;
        var a = new SoftDoc { Id = Guid.NewGuid(), Title = "qa-a" };
        var b = new SoftDoc { Id = Guid.NewGuid(), Title = "qa-b" };
        await SoftDocOrm.InsertAsync(db, a);
        await SoftDocOrm.InsertAsync(db, b);
        var del = SoftDocOrm.Query(db).Where(d => d.Title == "qa-a").CompileDelete();
        Assert.Equal(1, await db.ExecuteAsync(del));
        Assert.Null(await SoftDocOrm.GetAsync(db, a.Id));
        Assert.NotNull(await SoftDocOrm.GetAsync(db, b.Id));
        Assert.Equal(1, await Engine.ScalarAsync("SELECT count(*) FROM it_soft_docs WHERE title = 'qa-a' AND deleted_at IS NOT NULL"));
        // the live filter applies to a compiled select and a second delete finds nothing live
        Assert.Equal(0, await db.ExecuteAsync(del));
        var restore = SoftDocOrm.Query(db).CompileRestore([a.Id], null);
        Assert.Equal(1, await db.ExecuteAsync(restore));
        Assert.NotNull(await SoftDocOrm.GetAsync(db, a.Id));
        // unit: delete then rollback
        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            Assert.Equal(1, await unit.ExecuteAsync(SoftDocOrm.Query(db).Where(d => d.Title == "qa-b").CompileDelete()));
        }
        Assert.NotNull(await SoftDocOrm.GetAsync(db, b.Id));
        // purge by predicate removes trashed and live rows alike (LiveScope.Never)
        var purge = SoftDocOrm.Query(db).Where(d => d.Title == "qa-a").CompilePurge();
        Assert.Equal(1, await db.ExecuteAsync(purge));
        Assert.Equal(0, await Engine.ScalarAsync("SELECT count(*) FROM it_soft_docs WHERE title = 'qa-a'"));
        var purgeIds = SoftDocOrm.Query(db).CompilePurge([b.Id], null);
        await RunAsync(db, "SoftDoc.CompilePurge(ids)", purgeIds);
        Assert.Equal(0, await Engine.ScalarAsync("SELECT count(*) FROM it_soft_docs WHERE title = 'qa-b'"));
    }

    [SkippableFact(DisplayName = "QA variants and composite keys through the executor")]
    public async Task Variants_and_composite()
    {
        var db = Db;
        var k = new KanbanWorkspace { Id = Guid.NewGuid(), Name = "qa-same", Layout = new("dark", 2, []) };
        var l = new ListWorkspace { Id = Guid.NewGuid(), Name = "qa-same", Items = 1 };
        await KanbanWorkspaceOrm.InsertAsync(db, k);
        await ListWorkspaceOrm.InsertAsync(db, l);
        var sel = KanbanWorkspaceOrm.Query(db).Where(w => w.Name == "qa-same").CompileSelect();
        Q.Log("VARIANT select text: " + sel.Text);
        var rows = await db.RowsAsync(sel, r => r.FieldCount);
        Assert.Single(rows);
        var upd = KanbanWorkspaceOrm.Query(db).Where(w => w.Name == "qa-same").Set(w => w.Name, "qa-renamed").CompileUpdate();
        Assert.Equal(1, await db.ExecuteAsync(upd));
        var del = ListWorkspaceOrm.Query(db).Where(w => w.Name == "qa-same").CompileDelete();
        Assert.Equal(1, await db.ExecuteAsync(del));
        Assert.Equal(1, await Engine.ScalarAsync("SELECT count(*) FROM it_workspaces WHERE name = 'qa-renamed'"));

        var line = new Line { OrderId = Guid.NewGuid(), Code = "qa", Qty = 1 };
        await LineOrm.InsertAsync(db, line);
        Assert.Equal(1, await db.ExecuteAsync(LineOrm.Query(db).Where(x => x.Code == "qa").Set(x => x.Qty, 5).CompileUpdate()));
        Assert.Equal(1, await db.ExecuteAsync(LineOrm.Query(db).Where(x => x.Code == "qa").CompileDelete()));
    }

    [SkippableFact(DisplayName = "QA json and soft json through the executor")]
    public async Task Json_entities()
    {
        var db = Db;
        var s = new Setting { Id = Guid.NewGuid(), Name = "qa-json", Prefs = new("dark", 3, ["x"]) };
        await SettingOrm.InsertAsync(db, s);
        var sel = SettingOrm.Query(db).Where(x => x.Name == "qa-json").CompileSelect();
        await RunAsync(db, "Setting.CompileSelect", sel);
        var upd = SettingOrm.Query(db).Where(x => x.Name == "qa-json").Set(x => x.Name, "qa-json2").CompileUpdate();
        Assert.Equal(1, await db.ExecuteAsync(upd));
        var proj = SettingOrm.Query(db).Where(x => x.Name == "qa-json2").CompileProject([x => x.Prefs]);
        await RunAsync(db, "Setting.CompileProject json column", proj);
        var del = SettingOrm.Query(db).Where(x => x.Name == "qa-json2").CompileDelete();
        Assert.Equal(1, await db.ExecuteAsync(del));
        var ss = new SoftSetting { Id = Guid.NewGuid(), Prefs = new("dark", 3, []) };
        await SoftSettingOrm.InsertAsync(db, ss);
        await RunAsync(db, "SoftSetting.CompileSelect", SoftSettingOrm.Query(db).CompileSelect());
        await RunAsync(db, "SoftSetting.CompilePurge(ids)", SoftSettingOrm.Query(db).CompilePurge([ss.Id], null));
    }

    [SkippableFact(DisplayName = "QA scalar and rows semantics on a real engine")]
    public async Task Scalar_and_rows()
    {
        var db = Db;
        var t = new Ticket { Title = "qa-t" };
        await TicketOrm.InsertAsync(db, t);
        var none = new Select([new ColumnRef("title")], new TableRef("it_tickets"), new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(0, "no-such"))]));
        Assert.Null(await db.ScalarAsync<string?>(none));
        Assert.Equal(0L, await db.ScalarAsync<long>(new Select([new ColumnRef("id")], new TableRef("it_tickets"), new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(0, "no-such"))]))));
        Assert.Equal("qa-t", await db.ScalarAsync<string>(new Select([new ColumnRef("title")], new TableRef("it_tickets"), new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(0, "qa-t"))]))));
        var maxNull = new Select([new Aggregate(AggregateFn.Max, new ColumnRef("id"))], new TableRef("it_tickets"), new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(0, "no-such"))]));
        Assert.Null(await db.ScalarAsync<long?>(maxNull));
        // a delete with RETURNING through Scalar and Rows, on the context and in a unit
        var ret = new Delete(new TableRef("it_tickets"), new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(0, "qa-t"))]), new Returning([new ColumnRef("id"), new ColumnRef("title")]));
        var rows = await db.RowsAsync(ret, r => (r.GetInt64(0), r.GetString(1)));
        Assert.Single(rows);
        Assert.Equal("qa-t", rows[0].Item2);
        await TicketOrm.InsertAsync(db, new Ticket { Title = "qa-u" });
        var retU = new Delete(new TableRef("it_tickets"), new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(0, "qa-u"))]), new Returning([new ColumnRef("id")]));
        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            Assert.True(await unit.ScalarAsync<long>(retU) > 0);
        }
        Assert.Equal(1, await Engine.ScalarAsync("SELECT count(*) FROM it_tickets WHERE title = 'qa-u'"));
        // twice in a row on the context: the writer gate must be released between them (SQLite)
        for (var i = 0; i < 3; i++)
        {
            await TicketOrm.InsertAsync(db, new Ticket { Title = "qa-v" + i });
            var r = new Delete(new TableRef("it_tickets"), new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(0, "qa-v" + i))]), new Returning([new ColumnRef("id")]));
            Assert.True(await db.ScalarAsync<long>(r) > 0);
        }
    }
}

public sealed class SqliteQaQueryRuns(SqliteEngine engine) : QaQueryRuns<SqliteEngine>(engine);

public sealed class PostgresQaQueryRuns(PostgresEngine engine) : QaQueryRuns<PostgresEngine>(engine);
