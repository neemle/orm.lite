using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.JsonDocuments;

/// <summary>ORML-159 on a real engine: a [JsonColumn] property goes through the built-in codec on every write and read path.</summary>
public abstract class JsonColumnTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    private static Setting New(string name, Preferences prefs) => new()
    {
        Id = Guid.NewGuid(), Name = name, Prefs = prefs, Labels = ["a", "b"], Pin = new Origin(3, 4), Anchor = new Origin(5, 6),
    };

    private static void Same(Preferences expected, Preferences actual)
    {
        Assert.Equal(expected.Theme, actual.Theme);
        Assert.Equal(expected.Size, actual.Size);
        Assert.Equal(expected.Tags, actual.Tags);
    }

    private Task<string?> StoredAsync(string column, string name) =>
        Engine.TextAsync("SELECT " + column + " FROM it_settings WHERE name = '" + name + "'");

    [SkippableFact(DisplayName = "AC1 insert then read: every [JsonColumn] shape round-trips and the column holds what the codec wrote")]
    public async Task Insert_and_read_round_trip()
    {
        var db = Db;
        var setting = New("insert", new Preferences("dark", 12, ["x", "y"]));
        await SettingOrm.InsertAsync(db, setting);

        var read = (await SettingOrm.GetAsync(db, setting.Id))!;
        Same(setting.Prefs, read.Prefs);
        Assert.Equal(["a", "b"], read.Labels);
        Assert.Equal(new Origin(3, 4), read.Pin);
        Assert.Equal(new Origin(5, 6), read.Anchor);
        var stored = await StoredAsync("prefs", "insert");
        Assert.Contains("\"theme\"", stored);
        Assert.True(Jsonb.SameDocument(Jsonb.Parse(Neemle.JsonLite.JsonCodec.Write(setting.Prefs)), Jsonb.Parse(stored!)));
    }

    [SkippableFact(DisplayName = "AC1 a null nullable [JsonColumn] is SQL NULL, not a JSON null, and reads back null")]
    public async Task A_null_value_stays_sql_null()
    {
        var db = Db;
        var setting = New("nulls", new Preferences("dark", 1, []));
        setting.Labels = null;
        setting.Pin = null;
        await SettingOrm.InsertAsync(db, setting);

        Assert.Equal(1, await Engine.ScalarAsync("SELECT count(*) FROM it_settings WHERE name = 'nulls' AND labels IS NULL AND pin IS NULL"));
        var read = (await SettingOrm.GetAsync(db, setting.Id))!;
        Assert.Null(read.Labels);
        Assert.Null(read.Pin);
    }

    [SkippableFact(DisplayName = "AC1 update writes the new document through the codec")]
    public async Task Update_round_trip()
    {
        var db = Db;
        var setting = New("update", new Preferences("dark", 1, ["x"]));
        await SettingOrm.InsertAsync(db, setting);

        setting.Prefs = new Preferences("light", 2, ["z"]);
        setting.Labels = null;
        await SettingOrm.UpdateAsync(db, setting);

        var read = (await SettingOrm.GetAsync(db, setting.Id))!;
        Same(setting.Prefs, read.Prefs);
        Assert.Null(read.Labels);
    }

    [SkippableFact(DisplayName = "AC1 upsert and a bulk insert take a typed value in a Row and write it through the codec")]
    public async Task Upsert_and_insert_many_round_trip()
    {
        var db = Db;
        var id = Guid.NewGuid();
        Row<Setting> Row(Preferences prefs) => new Row<Setting>()
            .With(s => s.Id, id).With(s => s.Name, "upsert").With(s => s.Prefs, prefs).With(s => s.Anchor, new Origin(1, 1));

        await SettingOrm.Query(db).UpsertAsync(Row(new Preferences("dark", 1, ["a"])), [s => s.Id], OnConflict.DoNothing);
        Same(new Preferences("dark", 1, ["a"]), (await SettingOrm.GetAsync(db, id))!.Prefs);
        await SettingOrm.Query(db).UpsertAsync(
            Row(new Preferences("light", 7, ["b"])), [s => s.Id], OnConflict.DoUpdate, [UpsertSet<Setting>.Inserted(s => s.Prefs)]);
        Same(new Preferences("light", 7, ["b"]), (await SettingOrm.GetAsync(db, id))!.Prefs);

        var many = new Row<Setting>().With(s => s.Id, Guid.NewGuid()).With(s => s.Name, "many")
            .With(s => s.Prefs, new Preferences("blue", 3, [])).With(s => s.Anchor, new Origin(2, 2))
            .With(s => s.Labels, Jsonb.Parse("[\"raw\"]"));
        Assert.Equal(1, await SettingOrm.Query(db).InsertManyAsync([many]));
        var read = (await SettingOrm.Query(db).Where(s => s.Name == "many").FirstOrDefaultAsync())!;
        Same(new Preferences("blue", 3, []), read.Prefs);
        Assert.Equal(["raw"], read.Labels);
    }

    [SkippableFact(DisplayName = "AC1 Set and a JSON merge on a [JsonColumn] write a document the typed read understands")]
    public async Task Set_and_merge()
    {
        var db = Db;
        var setting = New("set", new Preferences("dark", 1, ["x"]));
        await SettingOrm.InsertAsync(db, setting);

        await SettingOrm.Query(db).Where(s => s.Id == setting.Id).Set(s => s.Prefs, new Preferences("green", 4, ["q"])).UpdateAsync();
        Same(new Preferences("green", 4, ["q"]), (await SettingOrm.GetAsync(db, setting.Id))!.Prefs);

        await SettingOrm.Query(db).Where(s => s.Id == setting.Id).SetJsonMerge(s => s.Prefs, Jsonb.Parse("{\"size\":9}")).UpdateAsync();
        Same(new Preferences("green", 9, ["q"]), (await SettingOrm.GetAsync(db, setting.Id))!.Prefs);

        var wrong = Assert.Throws<ArgumentException>(() => SettingOrm.Query(db).Where(s => s.Id == setting.Id).Set(s => s.Prefs, "{}"));
        Assert.Contains("Preferences", wrong.Message);
    }

    [SkippableFact(DisplayName = "AC1 the JSON query helpers filter on a [JsonColumn] property")]
    public async Task Query_helpers_work()
    {
        var db = Db;
        await SettingOrm.InsertAsync(db, New("helper-a", new Preferences("sepia", 1, ["red", "green"])));
        await SettingOrm.InsertAsync(db, New("helper-b", new Preferences("night", 2, ["blue"])));
        string[] any = ["green", "none"];

        async Task<string[]> Names(System.Linq.Expressions.Expression<Func<Setting, bool>> where) =>
            [.. (await SettingOrm.Query(db).Where(s => s.Name.StartsWith("helper-")).Where(where).ToListAsync()).Select(s => s.Name).Order()];

        Assert.Equal(["helper-a"], await Names(s => global::Neemle.OrmLite.Db.JsonKeyEquals(s.Prefs, "theme", "sepia", JsonValueOrder.Text)));
        Assert.Equal(["helper-b"], await Names(s => global::Neemle.OrmLite.Db.JsonKeyEquals(s.Prefs, "size", "2", JsonValueOrder.Number)));
        Assert.Equal(["helper-a", "helper-b"], await Names(s => global::Neemle.OrmLite.Db.JsonHasKey(s.Prefs, "tags")));
        Assert.Equal(["helper-b"], await Names(s => global::Neemle.OrmLite.Db.JsonArrayContainsString(s.Prefs, "tags", "blue")));
        Assert.Equal(["helper-a"], await Names(s => global::Neemle.OrmLite.Db.JsonArrayContainsAny(s.Prefs, "tags", any)));
        await Assert.ThrowsAsync<NotSupportedException>(() => Names(s => global::Neemle.OrmLite.Db.JsonHasKey(s.Name, "tags")));
    }

    [SkippableFact(DisplayName = "AC3 the same document written again records no history; a changed one records the old document")]
    public async Task Change_detection_follows_the_document()
    {
        var db = Db;
        var soft = new SoftSetting { Id = Guid.NewGuid(), Prefs = new Preferences("dark", 1, ["x"]) };
        await SoftSettingOrm.InsertAsync(db, soft);
        const string count = "SELECT count(*) FROM row_history WHERE source_table = 'it_soft_settings'";

        soft.Prefs = new Preferences("dark", 1, ["x"]);
        await SoftSettingOrm.UpdateAsync(db, soft);
        await SoftSettingOrm.Query(db).Where(s => s.Id == soft.Id).Set(s => s.Prefs, new Preferences("dark", 1, ["x"])).UpdateAsync();
        Assert.Equal(0, await Engine.ScalarAsync(count));

        soft.Prefs = new Preferences("dark", 2, ["x"]);
        await SoftSettingOrm.UpdateAsync(db, soft);
        Assert.Equal(1, await Engine.ScalarAsync(count));
        var old = await Engine.TextAsync("SELECT old_values FROM row_history WHERE source_table = 'it_soft_settings'");
        Assert.Contains("size", old);
    }
}

public sealed class SqliteJsonColumnTests(SqliteEngine engine) : JsonColumnTests<SqliteEngine>(engine);

public sealed class PostgresJsonColumnTests(PostgresEngine engine) : JsonColumnTests<PostgresEngine>(engine);
