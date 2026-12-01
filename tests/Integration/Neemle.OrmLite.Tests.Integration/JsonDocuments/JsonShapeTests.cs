using Neemle.JsonLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.JsonDocuments;

/// <summary>
/// ORML-309 on a real engine: Neemle.JsonLite is the built-in codec, so a [JsonColumn] of a record, a class, a struct, a
/// list, a dictionary or a JsonLiteValue, each also nullable, is written and read on every path with nothing bound.
/// </summary>
public abstract class JsonShapeTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    private static JsonShape Full(string name) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Record = new Preferences("dark", 2, ["x"]),
        RecordOrNull = new Preferences("sepia", 3, []),
        Owner = new Profile { Name = "ann", Level = 4 },
        OwnerOrNull = new Profile { Name = "bob", Level = 5 },
        Point = new Origin(1, 2),
        PointOrNull = new Origin(3, 4),
        Strings = ["a", "b"],
        StringsOrNull = ["c"],
        Counts = new Dictionary<string, int> { ["one"] = 1 },
        CountsOrNull = new Dictionary<string, int> { ["two"] = 2 },
        Value = JsonLiteValue.Parse("{\"k\":[1,2,{\"z\":null}]}"),
        ValueOrNull = JsonLiteValue.Parse("[true,\"s\"]"),
    };

    private static void AssertFull(JsonShape expected, JsonShape actual)
    {
        Assert.Equal(expected.Record, actual.Record, PreferencesComparer.Instance);
        Assert.Equal(expected.RecordOrNull, actual.RecordOrNull, PreferencesComparer.Instance);
        Assert.Equal((expected.Owner.Name, expected.Owner.Level), (actual.Owner.Name, actual.Owner.Level));
        Assert.Equal((expected.OwnerOrNull!.Name, expected.OwnerOrNull.Level), (actual.OwnerOrNull!.Name, actual.OwnerOrNull.Level));
        Assert.Equal(expected.Point, actual.Point);
        Assert.Equal(expected.PointOrNull, actual.PointOrNull);
        Assert.Equal(expected.Strings, actual.Strings);
        Assert.Equal(expected.StringsOrNull, actual.StringsOrNull);
        Assert.Equal(expected.Counts, actual.Counts);
        Assert.Equal(expected.CountsOrNull, actual.CountsOrNull);
        Assert.Equal(expected.Value, actual.Value);
        Assert.Equal(expected.ValueOrNull, actual.ValueOrNull);
    }

    [SkippableFact(DisplayName = "AC1 insert then read: every shape, nullable or not, round-trips with no codec bound")]
    public async Task Insert_and_read_every_shape()
    {
        var shape = Full("insert");
        await JsonShapeOrm.InsertAsync(Db, shape);

        AssertFull(shape, (await JsonShapeOrm.GetAsync(Db, shape.Id))!);
    }

    [SkippableFact(DisplayName = "AC1 a null nullable shape is SQL NULL and reads back null")]
    public async Task Null_is_sql_null()
    {
        var shape = Full("nulls");
        shape.RecordOrNull = null;
        shape.OwnerOrNull = null;
        shape.PointOrNull = null;
        shape.StringsOrNull = null;
        shape.CountsOrNull = null;
        shape.ValueOrNull = null;
        await JsonShapeOrm.InsertAsync(Db, shape);

        const string nulls = "SELECT count(*) FROM it_json_shapes WHERE name = 'nulls' AND record_or_null IS NULL AND owner_or_null IS NULL "
            + "AND point_or_null IS NULL AND strings_or_null IS NULL AND counts_or_null IS NULL AND value_or_null IS NULL";
        Assert.Equal(1, await Engine.ScalarAsync(nulls));
        var read = (await JsonShapeOrm.GetAsync(Db, shape.Id))!;
        Assert.Null(read.RecordOrNull);
        Assert.Null(read.OwnerOrNull);
        Assert.Null(read.PointOrNull);
        Assert.Null(read.StringsOrNull);
        Assert.Null(read.CountsOrNull);
        Assert.Null(read.ValueOrNull);
    }

    [SkippableFact(DisplayName = "AC1 update, upsert, a bulk insert, Set and SetCoalesce write every shape through the codec")]
    public async Task Every_write_path()
    {
        var shape = Full("paths");
        await JsonShapeOrm.InsertAsync(Db, shape);

        shape.Owner = new Profile { Name = "cy", Level = 9 };
        shape.Counts = new Dictionary<string, int> { ["n"] = 7 };
        shape.Value = JsonLiteValue.Parse("[1]");
        await JsonShapeOrm.UpdateAsync(Db, shape);
        AssertFull(shape, (await JsonShapeOrm.GetAsync(Db, shape.Id))!);

        Row<JsonShape> Row(Guid id, string name) => new Row<JsonShape>().With(s => s.Id, id).With(s => s.Name, name)
            .With(s => s.Record, new Preferences("r", 1, ["q"])).With(s => s.Owner, new Profile { Name = name })
            .With(s => s.Point, new Origin(7, 8)).With(s => s.Strings, new List<string> { "s" }).With(s => s.Counts, new Dictionary<string, int> { ["u"] = 1 })
            .With(s => s.Value, JsonLiteValue.Parse("{\"u\":1}")).With(s => s.RecordOrNull, new Preferences("o", 2, []))
            .With(s => s.OwnerOrNull, new Profile { Name = "on" }).With(s => s.PointOrNull, new Origin(9, 9))
            .With(s => s.StringsOrNull, new List<string> { "on" }).With(s => s.CountsOrNull, new Dictionary<string, int> { ["on"] = 1 })
            .With(s => s.ValueOrNull, JsonLiteValue.Parse("1"));

        var upsert = Guid.NewGuid();
        await JsonShapeOrm.Query(Db).UpsertAsync(Row(upsert, "upsert"), [s => s.Id], OnConflict.DoNothing);
        Assert.Equal("upsert", (await JsonShapeOrm.GetAsync(Db, upsert))!.Owner.Name);
        await JsonShapeOrm.Query(Db).UpsertAsync(Row(upsert, "again"), [s => s.Id], OnConflict.DoUpdate,
            [UpsertSet<JsonShape>.Inserted(s => s.Owner), UpsertSet<JsonShape>.Inserted(s => s.CountsOrNull)]);
        Assert.Equal("again", (await JsonShapeOrm.GetAsync(Db, upsert))!.Owner.Name);

        var many = Guid.NewGuid();
        Assert.Equal(1, await JsonShapeOrm.Query(Db).InsertManyAsync([Row(many, "many")]));
        Assert.Equal(new Origin(7, 8), (await JsonShapeOrm.GetAsync(Db, many))!.Point);

        await JsonShapeOrm.Query(Db).Where(s => s.Id == many).Set(s => s.Strings, new List<string> { "set" })
            .Set(s => s.Value, JsonLiteValue.Parse("\"set\"")).UpdateAsync();
        var set = (await JsonShapeOrm.GetAsync(Db, many))!;
        Assert.Equal(["set"], set.Strings);
        Assert.Equal(JsonLiteValue.Parse("\"set\""), set.Value);

        // SetCoalesce writes a value, and leaves the column as it is when the value is null.
        var other = Full("coalesce");
        other.StringsOrNull = ["kept"];
        await JsonShapeOrm.InsertAsync(Db, other);
        await JsonShapeOrm.Query(Db).Where(s => s.Id == other.Id)
            .SetCoalesce(s => s.CountsOrNull, new Dictionary<string, int> { ["filled"] = 1 })
            .SetCoalesce(s => s.StringsOrNull, null).UpdateAsync();
        var coalesced = (await JsonShapeOrm.GetAsync(Db, other.Id))!;
        Assert.Equal(new Dictionary<string, int> { ["filled"] = 1 }, coalesced.CountsOrNull);
        Assert.Equal(["kept"], coalesced.StringsOrNull);
    }

    [SkippableTheory(DisplayName = "AC3 a stored document the type cannot read is JsonLite's JsonException, not wrapped")]
    [InlineData("record", "[1,2]")]
    [InlineData("record", "{\"theme\":[1]}")]
    public async Task A_document_of_the_wrong_shape_is_a_json_exception(string column, string document)
    {
        var shape = Full("bad-" + document.Length + column);
        await JsonShapeOrm.InsertAsync(Db, shape);
        await Engine.TextAsync("UPDATE it_json_shapes SET " + column + " = '" + document + "' WHERE name = '" + shape.Name + "'");

        var thrown = await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => JsonShapeOrm.GetAsync(Db, shape.Id));
        Assert.IsAssignableFrom<System.Text.Json.JsonException>(thrown);
    }

    // Section 803 reviewer tests (ORML-309 FULL round 2, T10 Security and T12 Speed). Proposed by the cross-agent reviewer;
    // placed with mechanical path fixes only.
    [SkippableFact(DisplayName = "S5 a deep stored document is a JsonException from the read, not a crash (ORML-309 round 2)")]
    public async Task A_deep_stored_document_is_a_json_exception()
    {
        var shape = Full("deep");
        await JsonShapeOrm.InsertAsync(Db, shape);
        var deep = new string('[', 200) + new string(']', 200);
        await Engine.TextAsync("UPDATE it_json_shapes SET value = '" + deep + "' WHERE name = 'deep'");

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => JsonShapeOrm.GetAsync(Db, shape.Id));
    }

    [SkippableFact(DisplayName = "P1 a 4 MB document round-trips through the codec and the engine (ORML-309 round 2)")]
    public async Task A_large_document_round_trips()
    {
        var shape = Full("large");
        shape.Value = JsonLiteValue.Parse("{\"blob\":\"" + new string('\u00e9', 2_000_000) + "\"}");
        await JsonShapeOrm.InsertAsync(Db, shape);

        Assert.Equal(shape.Value, (await JsonShapeOrm.GetAsync(Db, shape.Id))!.Value);
    }

    private sealed class PreferencesComparer : IEqualityComparer<Preferences?>
    {
        internal static readonly PreferencesComparer Instance = new();

        public bool Equals(Preferences? x, Preferences? y) =>
            x is null ? y is null : y is not null && x.Theme == y.Theme && x.Size == y.Size && x.Tags.SequenceEqual(y.Tags);

        public int GetHashCode(Preferences? obj) => obj?.Theme.GetHashCode() ?? 0;
    }
}

public sealed class SqliteJsonShapeTests(SqliteEngine engine) : JsonShapeTests<SqliteEngine>(engine);

public sealed class PostgresJsonShapeTests(PostgresEngine engine) : JsonShapeTests<PostgresEngine>(engine);
