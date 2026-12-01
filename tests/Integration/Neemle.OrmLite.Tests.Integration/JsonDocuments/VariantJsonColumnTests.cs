using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.JsonDocuments;

/// <summary>
/// ORML-123 with ORML-159 on a real engine: a variant's own [JsonColumn] goes through the built-in codec whether the row is
/// written by the variant's repository or by the root's, and reads back through both.
/// </summary>
public abstract class VariantJsonColumnTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    private static KanbanWorkspace New(string name, Preferences layout) => new()
    {
        Id = Guid.NewGuid(), Name = name, Layout = layout, Lanes = ["todo", "done"],
    };

    private static void Same(Preferences expected, Preferences actual)
    {
        Assert.Equal(expected.Theme, actual.Theme);
        Assert.Equal(expected.Size, actual.Size);
        Assert.Equal(expected.Tags, actual.Tags);
    }

    private Task<string?> StoredAsync(string column, string name) =>
        Engine.TextAsync("SELECT " + column + " FROM it_workspaces WHERE name = '" + name + "'");

    [SkippableFact(DisplayName = "a variant's own [JsonColumn] inserted by the variant repository reads back through the variant and the root")]
    public async Task Variant_insert_round_trips()
    {
        var db = Db;
        var board = New("variant", new Preferences("dark", 3, ["x"]));
        await KanbanWorkspaceOrm.InsertAsync(db, board);

        var own = (await KanbanWorkspaceOrm.GetAsync(db, board.Id))!;
        Same(board.Layout, own.Layout);
        Assert.Equal(["todo", "done"], own.Lanes);
        var viaRoot = Assert.IsType<KanbanWorkspace>(await WorkspaceOrm.GetAsync(db, board.Id));
        Same(board.Layout, viaRoot.Layout);
        var stored = await StoredAsync("layout", "variant");
        Assert.True(Jsonb.SameDocument(Jsonb.Parse(Neemle.JsonLite.JsonCodec.Write(board.Layout)), Jsonb.Parse(stored!)));
    }

    [SkippableFact(DisplayName = "the root repository writes a variant's own [JsonColumn] through the codec, and a sibling row leaves it NULL")]
    public async Task Root_insert_writes_through_the_codec()
    {
        var db = Db;
        var board = New("root", new Preferences("light", 7, ["y", "z"]));
        await WorkspaceOrm.InsertAsync(db, board);
        await WorkspaceOrm.InsertAsync(db, new ListWorkspace { Id = Guid.NewGuid(), Name = "sibling", Items = 2 });

        var stored = await StoredAsync("layout", "root");
        Assert.True(Jsonb.SameDocument(Jsonb.Parse(Neemle.JsonLite.JsonCodec.Write(board.Layout)), Jsonb.Parse(stored!)));
        var read = (await KanbanWorkspaceOrm.GetAsync(db, board.Id))!;
        Same(board.Layout, read.Layout);
        Assert.Equal(1, await Engine.ScalarAsync(
            "SELECT count(*) FROM it_workspaces WHERE name = 'sibling' AND layout IS NULL AND lanes IS NULL"));
    }

    [SkippableFact(DisplayName = "an update by the variant or the root repository writes the new document; a null list is SQL NULL")]
    public async Task Updates_write_the_new_document()
    {
        var db = Db;
        var board = New("update", new Preferences("dark", 1, []));
        await KanbanWorkspaceOrm.InsertAsync(db, board);

        board.Layout = new Preferences("light", 2, ["a"]);
        board.Lanes = null;
        await KanbanWorkspaceOrm.UpdateAsync(db, board);
        var read = (await KanbanWorkspaceOrm.GetAsync(db, board.Id))!;
        Same(board.Layout, read.Layout);
        Assert.Null(read.Lanes);
        Assert.Equal(1, await Engine.ScalarAsync("SELECT count(*) FROM it_workspaces WHERE name = 'update' AND lanes IS NULL"));

        board.Layout = new Preferences("dark", 9, ["b"]);
        await WorkspaceOrm.UpdateAsync(db, board);
        Same(board.Layout, ((KanbanWorkspace)(await WorkspaceOrm.GetAsync(db, board.Id))!).Layout);
    }
}

public sealed class SqliteVariantJsonColumnTests(SqliteEngine engine) : VariantJsonColumnTests<SqliteEngine>(engine);

public sealed class PostgresVariantJsonColumnTests(PostgresEngine engine) : VariantJsonColumnTests<PostgresEngine>(engine);
