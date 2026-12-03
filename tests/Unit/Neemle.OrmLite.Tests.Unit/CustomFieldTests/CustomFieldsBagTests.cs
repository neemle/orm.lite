using Neemle.JsonLite;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-310 AC2, AC3 and AC6 on the bag itself (Unit tier, no engine): every value type through the stored text, null and
/// absent, the one exception of a read that does not fit, the name grammar at every member, the canonical order of the
/// names and what a stored column may hold.
/// </summary>
public sealed class CustomFieldsBagTests
{
    private static CustomFields Back(CustomFields bag) => CustomFields.FromStorage(CustomFields.Document(bag).Json);

    private static string Stored(CustomFields bag) => CustomFields.Document(bag).Json;

    [Fact(DisplayName = "AC2 every value type round-trips through the stored text: decimal keeps its scale, the offset and the list order stay, a double is value-equal")]
    public void Every_value_type_round_trips()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var at = new DateTimeOffset(2026, 12, 3, 10, 30, 15, 250, TimeSpan.FromMinutes(330));
        var bag = new CustomFields()
            .Set("text", "a \"quoted\" é text")
            .Set("flag", true)
            .Set("small", -7)
            .Set("big", 9_000_000_000L)
            .Set("price", 1.50m)
            .Set("ratio", 0.1d)
            .Set("ident", id)
            .Set("day", new DateOnly(2026, 2, 28))
            .Set("moment", at)
            .Set<IReadOnlyList<string>>("tags", ["b", "a", "b", ""])
            .Set("any", JsonLiteValue.Parse("{\"x\":[1,2.50,null]}"));

        var back = Back(bag);

        Assert.Equal(11, back.Count);
        Assert.Equal("a \"quoted\" é text", back.Get<string>("text"));
        Assert.True(back.Get<bool>("flag"));
        Assert.Equal(-7, back.Get<int>("small"));
        Assert.Equal(9_000_000_000L, back.Get<long>("big"));
        Assert.Equal(1.50m, back.Get<decimal>("price"));
        Assert.Equal("1.50", back.Get<decimal>("price").ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0.1d, back.Get<double>("ratio"));
        Assert.Equal(id, back.Get<Guid>("ident"));
        Assert.Equal(new DateOnly(2026, 2, 28), back.Get<DateOnly>("day"));
        var moment = back.Get<DateTimeOffset>("moment");
        Assert.Equal(at, moment);
        Assert.Equal(TimeSpan.FromMinutes(330), moment.Offset);
        Assert.Equal(["b", "a", "b", ""], back.Get<IReadOnlyList<string>>("tags"));
        Assert.Equal(JsonLiteValue.Parse("{\"x\":[1,2.50,null]}"), back.Get<JsonLiteValue>("any"));
        Assert.Contains("\"price\":1.50", Stored(bag), StringComparison.Ordinal);
        Assert.Equal(Stored(bag), Stored(back));
    }

    [Fact(DisplayName = "AC2 a number reads as the type it fits and a value of any JSON kind reads as JsonLiteValue")]
    public void Numbers_and_json_values_read_where_they_fit()
    {
        var bag = CustomFields.FromStorage("{\"n\":12,\"f\":1.25,\"s\":\"x\",\"o\":{\"k\":1},\"a\":[1]}");

        Assert.Equal(12L, bag.Get<long>("n"));
        Assert.Equal(12m, bag.Get<decimal>("n"));
        Assert.Equal(12d, bag.Get<double>("n"));
        Assert.Equal(JsonLiteValue.Number(12), bag.Get<JsonLiteValue>("n"));
        Assert.Equal(JsonLiteKind.Object, bag.Get<JsonLiteValue>("o").Kind);
        Assert.Equal(JsonLiteKind.Array, bag.Get<JsonLiteValue>("a").Kind);
        Assert.False(bag.TryGet<int>("f", out _));
        Assert.True(bag.TryGet<double>("f", out var f) && f == 1.25d);
    }

    [Fact(DisplayName = "AC2 NaN, an infinity and a list with a null are an ArgumentException naming the field; a lone surrogate is refused too")]
    public void Values_JSON_cannot_carry_are_refused()
    {
        var bag = new CustomFields();

        Assert.Contains("'ratio'", Assert.Throws<ArgumentException>(() => bag.Set("ratio", double.NaN)).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => bag.Set("ratio", double.PositiveInfinity));
        Assert.Throws<ArgumentException>(() => bag.Set("ratio", double.NegativeInfinity));
        Assert.Contains("index 1", Assert.Throws<ArgumentException>(() => bag.Set<IReadOnlyList<string>>("tags", ["a", null!])).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => bag.Set("text", "bad \ud800 surrogate"));
        Assert.Equal(0, bag.Count);
    }

    [Fact(DisplayName = "AC2 Set with null removes the field, Set of JsonLiteValue.Null removes it, a stored JSON null reads as absent, and absent and removed read alike")]
    public void Null_absent_and_removed_read_the_same()
    {
        var bag = new CustomFields().Set("a", "x").Set("b", 1).Set("c", true).Set("d", "y");

        bag.Set<string>("a", null);
        bag.Set("b", JsonLiteValue.Null);
        bag.Set<IReadOnlyList<string>>("c", null);
        Assert.True(bag.Remove("d"));
        Assert.False(bag.Remove("d"));
        var stored = CustomFields.FromStorage("{\"n\":null,\"k\":1}");

        Assert.Equal(0, bag.Count);
        Assert.Equal(1, stored.Count);
        foreach (var (probe, name) in new[] { (bag, "a"), (bag, "b"), (bag, "c"), (bag, "d"), (bag, "never"), (stored, "n") })
        {
            Assert.False(probe.Contains(name));
            Assert.False(probe.TryGet<string>(name, out _));
            Assert.False(probe.TryGet<JsonLiteValue>(name, out _));
            var absent = Assert.Throws<CustomFieldException>(() => probe.Get<string>(name));
            Assert.Equal((name, "string", "absent"), (absent.Field, absent.Expected, absent.Stored));
        }
        Assert.Equal(["k"], stored.Names);
        Assert.Equal("{\"k\":1}", Stored(stored));
        Assert.Equal("{}", Stored(bag));
    }

    [Fact(DisplayName = "AC3 a read of another kind or a number that does not fit is ONE CustomFieldException naming the field, the type asked for and the stored kind; TryGet is false")]
    public void A_mismatch_is_one_documented_exception()
    {
        var bag = CustomFields.FromStorage(
            "{\"big\":3000000000,\"frac\":1.5,\"text\":\"x\",\"flag\":true,\"list\":[\"a\",1],\"obj\":{},\"id\":\"nope\",\"day\":\"2026-13-40\",\"moment\":\"2026-12-03T10:00:00\"}");

        void Refused<T>(string name, string stored)
        {
            var thrown = Assert.Throws<CustomFieldException>(() => bag.Get<T>(name));
            Assert.Equal(name, thrown.Field);
            Assert.Equal(stored, thrown.Stored);
            Assert.False(string.IsNullOrEmpty(thrown.Expected));
            Assert.Contains("'" + name + "'", thrown.Message, StringComparison.Ordinal);
            Assert.Contains(thrown.Expected, thrown.Message, StringComparison.Ordinal);
            Assert.Contains(stored, thrown.Message, StringComparison.Ordinal);
            Assert.False(bag.TryGet<T>(name, out var value));
            Assert.Equal(default, value);
        }

        Refused<int>("big", "number");
        Refused<int>("frac", "number");
        Refused<long>("frac", "number");
        Refused<int>("text", "string");
        Refused<string>("flag", "bool");
        Refused<bool>("text", "string");
        Refused<decimal>("text", "string");
        Refused<IReadOnlyList<string>>("list", "array");
        Refused<IReadOnlyList<string>>("obj", "object");
        Refused<Guid>("id", "string");
        Refused<Guid>("flag", "bool");
        Refused<DateOnly>("day", "string");
        Refused<DateTimeOffset>("moment", "string");
        Assert.Equal("int", Assert.Throws<CustomFieldException>(() => bag.Get<int>("big")).Expected);
        Assert.Equal("IReadOnlyList<string>", Assert.Throws<CustomFieldException>(() => bag.Get<IReadOnlyList<string>>("obj")).Expected);
        Assert.Equal(3_000_000_000L, bag.Get<long>("big"));
    }

    [Fact(DisplayName = "AC3 a type outside the eleven is a CustomFieldException at run time from Get, TryGet and Set; nullable value types and lists of another type are outside")]
    public void An_unsupported_type_is_refused_at_run_time()
    {
        var bag = new CustomFields().Set("n", 1);

        void Refused(Action call, string expected)
        {
            var thrown = Assert.Throws<CustomFieldException>(call);
            Assert.Equal(expected, thrown.Expected);
            Assert.Equal("n", thrown.Field);
        }

        Refused(() => bag.Get<float>("n"), "Single");
        Refused(() => bag.TryGet<short>("n", out _), "Int16");
        Refused(() => bag.Set("n", 1.5f), "Single");
        Refused(() => bag.Get<int?>("n"), "Nullable`1");
        Refused(() => bag.Set<int?>("n", 3), "Nullable`1");
        Refused(() => bag.Get<List<string>>("n"), "List`1");
        Refused(() => bag.Set("n", new List<string>()), "List`1");
        Refused(() => bag.Get<object>("n"), "Object");
        Refused(() => bag.Set<object>("n", "x"), "Object");
        Assert.Equal(1, bag.Get<int>("n"));
    }

    public static TheoryData<string> BadNames => new()
    {
        { "" }, { " " }, { "1a" }, { "a-b" }, { "a b" }, { "a.b" }, { "a/b" }, { "café" }, { "а" }, { "a\u0000b" },
        { "a\nb" }, { new string('a', 64) }, { "x'; DROP TABLE t; --" }, { "$" }, { "a­" },
    };

    [Theory(DisplayName = "AC6 a bad name is an ArgumentException naming the grammar at every member of the bag, and nothing is stored")]
    [MemberData(nameof(BadNames))]
    public void A_bad_name_is_refused_at_every_member(string name)
    {
        var bag = new CustomFields().Set("ok", 1);
        var calls = new Action[]
        {
            () => bag.Contains(name),
            () => bag.Get<int>(name),
            () => bag.TryGet<int>(name, out _),
            () => bag.Set(name, 1),
            () => bag.Set<string>(name, null),
            () => bag.Remove(name),
        };

        foreach (var call in calls)
        {
            var thrown = Assert.Throws<ArgumentException>(call);
            Assert.Contains("[A-Za-z_][A-Za-z0-9_]{0,62}", thrown.Message, StringComparison.Ordinal);
            Assert.Equal("name", thrown.ParamName);
        }
        Assert.Equal(["ok"], bag.Names);
    }

    [Fact(DisplayName = "AC6 a null name is an ArgumentNullException, and the message of a long or control-character name is cut and has no control characters")]
    public void A_null_or_odd_name_is_refused_safely()
    {
        var bag = new CustomFields();

        Assert.Throws<ArgumentNullException>(() => bag.Contains(null!));
        var thrown = Assert.Throws<ArgumentException>(() => bag.Remove(new string('a', 300) + "\r\n"));
        Assert.DoesNotContain('\n', thrown.Message);
        Assert.DoesNotContain('\r', thrown.Message);
        Assert.True(thrown.Message.Length < 400);
    }

    [Theory(DisplayName = "AC6 every name the grammar allows works: one letter, an underscore, upper case and digits after the first character")]
    [InlineData("a")]
    [InlineData("_")]
    [InlineData("Z")]
    [InlineData("_9")]
    [InlineData("Colour")]
    [InlineData("a_B_9")]
    public void A_legal_name_works(string name)
    {
        var bag = new CustomFields().Set(name, 5);

        Assert.True(bag.Contains(name));
        Assert.Equal(5, Back(bag).Get<int>(name));
    }

    [Fact(DisplayName = "AC6 a 63 character name works and a 64 character one is refused")]
    public void The_length_limit_is_63()
    {
        var edge = "A" + new string('z', 62);
        var bag = new CustomFields().Set(edge, 1);

        Assert.Equal(63, edge.Length);
        Assert.Equal(1, Back(bag).Get<int>(edge));
        Assert.Throws<ArgumentException>(() => bag.Set(edge + "z", 1));
    }

    [Fact(DisplayName = "AC2 names are case-sensitive: Colour and colour are two fields")]
    public void Names_are_case_sensitive()
    {
        var bag = new CustomFields().Set("Colour", "red").Set("colour", "blue");

        Assert.Equal(2, bag.Count);
        Assert.Equal("red", Back(bag).Get<string>("Colour"));
        Assert.Equal("blue", Back(bag).Get<string>("colour"));
        Assert.False(bag.Contains("COLOUR"));
    }

    [Fact(DisplayName = "D7 the names and the stored text are in the stored order (shorter first, then ordinal) whatever order they were set in")]
    public void Names_are_in_canonical_order()
    {
        var one = new CustomFields().Set("bb", 1).Set("a", 2).Set("ccc", 3).Set("B", 4).Set("aa", 5);
        var other = new CustomFields().Set("ccc", 3).Set("aa", 5).Set("B", 4).Set("a", 2).Set("bb", 1);

        Assert.Equal(["B", "a", "aa", "bb", "ccc"], one.Names);
        Assert.Equal(one.Names, other.Names);
        Assert.Equal("{\"B\":4,\"a\":2,\"aa\":5,\"bb\":1,\"ccc\":3}", Stored(one));
        Assert.Equal(Stored(one), Stored(other));
        Assert.Equal(one.Names, Back(one).Names);
    }

    [Fact(DisplayName = "D7 a key another tool stored under a name outside the grammar is kept and written back, listed in Names and Count, but cannot be named")]
    public void A_foreign_key_is_kept_but_unreachable()
    {
        var bag = CustomFields.FromStorage("{\"my-key\":\"kept\",\"é\":1,\"ok\":2}");

        Assert.Equal(3, bag.Count);
        Assert.Contains("my-key", bag.Names);
        Assert.Throws<ArgumentException>(() => bag.Get<string>("my-key"));
        Assert.Throws<ArgumentException>(() => bag.Remove("my-key"));
        bag.Set("ok", 3);
        var written = JsonLiteValue.Parse(Stored(bag));
        Assert.Equal("kept", written["my-key"]!.GetString());
        Assert.Equal(1, written["é"]!.GetInt32());
        Assert.Equal(3, written["ok"]!.GetInt32());
    }

    [Fact(DisplayName = "D3 a stored object with a repeated name keeps the last value, and a repeated name whose last value is null is absent")]
    public void A_repeated_stored_name_keeps_the_last()
    {
        var bag = CustomFields.FromStorage("{\"a\":1,\"a\":2,\"b\":1,\"b\":null}");

        Assert.Equal(2, bag.Get<int>("a"));
        Assert.False(bag.Contains("b"));
        Assert.Equal(["a"], bag.Names);
    }

    [Theory(DisplayName = "R3 a stored column value that is no JSON object is a CustomFieldException naming the kind")]
    [InlineData("[1]", "array")]
    [InlineData("\"x\"", "string")]
    [InlineData("12", "number")]
    [InlineData("true", "bool")]
    [InlineData("null", "null")]
    public void A_stored_non_object_is_refused(string json, string kind)
    {
        var thrown = Assert.Throws<CustomFieldException>(() => CustomFields.FromStorage(json));

        Assert.Equal(("object", kind), (thrown.Expected, thrown.Stored));
        Assert.False(string.IsNullOrEmpty(thrown.Field));
        Assert.Contains(kind, thrown.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => CustomFields.FromStorage(null!));
    }

    [Fact(DisplayName = "D7 an empty stored object is an empty bag, a null bag is written as the empty object, and the writer takes a bag only")]
    public void Empty_null_and_the_writer()
    {
        var empty = CustomFields.FromStorage("{}");

        Assert.Equal(0, empty.Count);
        Assert.Empty(empty.Names);
        Assert.Equal("{}", CustomFields.Document(null).Json);
        Assert.Equal("{}", CustomFields.Document(new CustomFields()).Json);
        Assert.Equal("{\"a\":1}", CustomFields.Writer(new CustomFields().Set("a", 1)));
        var wrong = Assert.Throws<ArgumentException>(() => CustomFields.Writer("{}"));
        Assert.StartsWith("a custom fields value must be a CustomFields or a Jsonb, not a String.", wrong.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC3 the eleven value types are the supported ones: each works for Set, Get and TryGet")]
    public void The_eleven_types_are_supported()
    {
        var bag = new CustomFields();

        bag.Set("t0", "s").Set("t1", true).Set("t2", 1).Set("t3", 2L).Set("t4", 3m).Set("t5", 4d).Set("t6", Guid.Empty)
            .Set("t7", new DateOnly(2026, 1, 1)).Set("t8", DateTimeOffset.UnixEpoch).Set<IReadOnlyList<string>>("t9", ["x"])
            .Set("t10", JsonLiteValue.True);

        Assert.Equal(11, bag.Count);
        Assert.True(bag.TryGet<string>("t0", out _) && bag.TryGet<bool>("t1", out _) && bag.TryGet<int>("t2", out _)
            && bag.TryGet<long>("t3", out _) && bag.TryGet<decimal>("t4", out _) && bag.TryGet<double>("t5", out _)
            && bag.TryGet<Guid>("t6", out _) && bag.TryGet<DateOnly>("t7", out _) && bag.TryGet<DateTimeOffset>("t8", out _)
            && bag.TryGet<IReadOnlyList<string>>("t9", out _) && bag.TryGet<JsonLiteValue>("t10", out _));
        Assert.Equal(DateTimeOffset.UnixEpoch, Back(bag).Get<DateTimeOffset>("t8"));
    }
}
