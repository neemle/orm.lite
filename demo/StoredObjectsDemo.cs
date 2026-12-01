using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17o: a migration drops a trigger, and on PostgreSQL the function the trigger runs, by name with typed
// operations and no SQL text. The trigger and the function are made first by a Raw migration the demo owns (their
// bodies are application logic, which the library does not write). A drop of an object that is not there is a no-op
// by default; SQLite has no stored functions, so DropFunction is refused there before any statement; and the objects
// row history installs cannot be dropped by name.
internal static class StoredObjectsDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var table = "stored_" + token;
        var trigger = "tr_stored_" + token;
        var function = "fn_stored_" + token;
        var sqlite = db.Provider.Id == "sqlite";

        var made = new MigrationBuilder(db.Provider).CreateTable(table, t => t.Column("id", ColumnType.Int64, false, true));
        if (sqlite)
            made.Raw("sqlite", $"CREATE TRIGGER {trigger} AFTER INSERT ON {table} BEGIN SELECT 1; END");
        else
            made.Raw("postgres", $"CREATE FUNCTION {function}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NULL; END $$")
                .Raw("postgres", $"CREATE TRIGGER {trigger} AFTER INSERT ON {table} FOR EACH ROW EXECUTE FUNCTION {function}()");
        var dropped = new MigrationBuilder(db.Provider).DropTrigger(table, trigger);
        if (!sqlite) dropped.DropFunction(function);
        var again = new MigrationBuilder(db.Provider).DropTrigger(table, trigger);

        await db.MigrateAsync(
        [
            MigrationContribution.Of("9005_stored_made_" + token, Reversibility.Irreversible, made.Nodes),
        ]);
        var before = await TriggersAsync(db, trigger);
        await db.MigrateAsync(
        [
            MigrationContribution.Of("9006_stored_dropped_" + token, Reversibility.Irreversible, dropped.Nodes),
        ]);
        var after = await TriggersAsync(db, trigger);
        var functionGone = sqlite || await FunctionsAsync(db, function) == 0;

        // Dropping what is already gone is not an error by default.
        await db.MigrateAsync(
        [
            MigrationContribution.Of("9007_stored_again_" + token, Reversibility.Irreversible, again.Nodes),
        ]);

        var functionRefused = await RefusedAsync<CapabilityNotSupportedException>(
            db, new DropFunction(function + "_x")) == sqlite;
        var ownedName = sqlite ? "orm_history_" + table + "_u" : "row_history_u";
        var ownedRefused = await RefusedAsync<LibraryOwnedObjectException>(db, new DropTrigger(table, ownedName, false));

        await using (var connection = await db.DataSource.OpenConnectionAsync())
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"DROP TABLE {table}";
            await command.ExecuteNonQueryAsync();
        }

        var ok = before == 1 && after == 0 && functionGone && functionRefused && ownedRefused;
        Console.WriteLine(
            $"17o. stored objects: trigger present {before == 1}, dropped by name {after == 0}, its function gone or "
            + $"unsupported {functionGone}, DropFunction answered by the provider's capability {functionRefused}, "
            + $"a row-history name refused {ownedRefused}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<bool> RefusedAsync<TException>(OrmContext db, Node operation)
        where TException : Exception
    {
        try
        {
            await MigrationRunner.ApplyAsync(db.DataSource, db.Provider, [operation]);
            return false;
        }
        catch (TException)
        {
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Task<long> TriggersAsync(OrmContext db, string trigger) => CountAsync(
        db,
        db.Provider.Id == "sqlite"
            ? $"SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND name = '{trigger}'"
            : $"SELECT count(*) FROM pg_trigger WHERE tgname = '{trigger}' AND NOT tgisinternal");

    private static Task<long> FunctionsAsync(OrmContext db, string function) =>
        CountAsync(db, $"SELECT count(*) FROM pg_proc WHERE proname = '{function}'");

    private static async Task<long> CountAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
