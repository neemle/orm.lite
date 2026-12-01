using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

// The demo references both providers, and SQLite stores no comment, so the build refuses each call of the two comment
// members (ORMLITE016). Each call below is made only after the runtime check of the provider's ObjectComment capability, or
// on purpose where that check says None, to show the refusal; the pragma is the documented way to say so.
#pragma warning disable ORMLITE016

namespace OrmLiteDemo;

// Chapter 17n: a table and a column carry a comment the database stores, set, replaced and removed with typed calls on the
// migration builder and read back through the schema catalog, with no SQL. PostgreSQL stores comments: the chapter sets
// them (a quote and a backslash in the text included, which the library writes safely), replaces them, removes them with
// a null text and reads each state. SQLite stores none, so the chapter shows the refusal by name, before any statement
// runs, and the catalog's null. The same chapter runs on both providers; it asks the provider's capability first.
internal static class ObjectComments
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var table = "commented_" + Guid.NewGuid().ToString("N")[..8];
        var create = new MigrationBuilder(db.Provider)
            .CreateTable(table, t => t.Column("id", ColumnType.Uuid).Column("title", ColumnType.Text));
        await MigrationRunner.ApplyAsync(db.DataSource, db.Provider, create.Nodes);
        try
        {
            var stores = db.Provider.Capabilities.Of(Capability.ObjectComment) != Support.None;
            var ok = stores ? await StoredAsync(db, table) : await RefusedAsync(db, table);
            Console.WriteLine(
                stores
                    ? $"17n. comments on {db.Provider.Id}: set, replaced and removed on a table and a column, read back each time: {(ok ? "ok" : "FAILED")}"
                    : $"17n. comments on {db.Provider.Id}: refused by name before any statement, the catalog reads none: {(ok ? "ok" : "FAILED")}");
            return ok;
        }
        finally
        {
            await MigrationRunner.ApplyAsync(db.DataSource, db.Provider, new MigrationBuilder(db.Provider).DropTable(table).Nodes);
        }
    }

    private static async Task<bool> StoredAsync(OrmContext db, string table)
    {
        await ApplyAsync(db, b => b
            .SetTableComment(table, "one row per note")
            .SetColumnComment(table, "title", "what the note is called"));
        var set = await ReadAsync(db, table);

        await ApplyAsync(db, b => b
            .SetTableComment(table, "one row per note; it's \\ safe to quote")
            .SetColumnComment(table, "title", "the note's title, in Ünïcode"));
        var replaced = await ReadAsync(db, table);

        await ApplyAsync(db, b => b.SetTableComment(table, null).SetColumnComment(table, "title", null));
        var removed = await ReadAsync(db, table);

        return set == ("one row per note", "what the note is called")
            && replaced == ("one row per note; it's \\ safe to quote", "the note's title, in Ünïcode")
            && removed == (null, null);
    }

    private static async Task<bool> RefusedAsync(OrmContext db, string table)
    {
        var refused = false;
        try
        {
            await ApplyAsync(db, b => b.SetTableComment(table, "one row per note"));
        }
        catch (CapabilityNotSupportedException refusal)
        {
            refused = refusal.Capability == Capability.ObjectComment && refusal.Provider == db.Provider.Id;
        }
        return refused && await ReadAsync(db, table) == (null, null);
    }

    private static Task ApplyAsync(OrmContext db, Action<MigrationBuilder> build)
    {
        var builder = new MigrationBuilder(db.Provider);
        build(builder);
        return MigrationRunner.ApplyAsync(db.DataSource, db.Provider, builder.Nodes);
    }

    private static async Task<(string? Table, string? Column)> ReadAsync(OrmContext db, string table)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        var catalog = db.Provider.CreateCatalog(connection);
        return (await catalog.TableCommentAsync(table), await catalog.ColumnCommentAsync(table, "title"));
    }
}
