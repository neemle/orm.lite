using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// ORML-280 on a real engine: every term and predicate of the builders decides the rows it should, through the typed
// statement executor of ORML-290 (a Select and a Delete carry the predicate as their filter), and the same predicates
// build the same partial index as the IndexCondition they convert from. The engine classes pass in what differs.
internal sealed class ColumnExpressionScenario(OrmContext db, string engine)
{
    private static readonly Guid FirstId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid SecondId = Guid.Parse("22222222-2222-4222-8222-222222222222");

    private static readonly string[] Columns = ["id", "name", "other", "rank", "price", "active", "ident", "at", "doc"];

    private sealed class Rows : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("ce_rows", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("name", ColumnType.Text)
                .Column("other", ColumnType.Text)
                .Column("rank", ColumnType.Int32)
                .DecimalColumn("price", 12, 2)
                .Column("active", ColumnType.Bool)
                .Column("ident", ColumnType.Uuid)
                .Column("at", ColumnType.Timestamp)
                .JsonbColumn("doc"))
            .InsertData("ce_rows", Columns,
                [1L, "Alpha", "alpha", 5, 9.50m, true, FirstId, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": 5, \"b\": true, \"s\": \"x\"}"],
                [2L, "beta", null, 10, 10.25m, false, SecondId, new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": 20, \"b\": false, \"s\": \"y\"}"],
                [3L, null, "gamma", null, null, null, null, null, null],
                [4L, "it's", "it's", 0, 100.00m, true, null, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": 1, \"b\": true, \"s\": \"it's\"}"],
                [5L, "ÄÖ", "äö", 7, 0.50m, false, FirstId, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": 7, \"b\": false}"],
                [6L, "", "", 5, 10.00m, true, SecondId, new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": \"x\", \"b\": \"maybe\"}"]);
    }

    // The weird names of ORML-280 I2: a column with a quote in its name, in a table made and filled by the builder.
    private sealed class Odd : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("ce_odd", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("we\"ird", ColumnType.Text))
            .InsertData("ce_odd", ["id", "we\"ird"], [1L, "x"], [2L, null]);
    }

    // JSON numbers a double cannot hold: beyond 2^53, beyond 17 and beyond 28 significant digits, one written with an exponent,
    // one that is no number, and a missing document.
    private sealed class Big : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("ce_big", t => t
                .Column("id", ColumnType.Int64, false, true)
                .JsonbColumn("doc"))
            .InsertData("ce_big", ["id", "doc"],
                [1L, "{\"n\": 9007199254740993}"],
                [2L, "{\"n\": 9007199254740992}"],
                [3L, "{\"n\": 12345678901234567890}"],
                [4L, "{\"n\": 123456789012345678901234567890.5}"],
                [5L, "{\"n\": \"x\"}"],
                [6L, "{\"n\": 1e3}"],
                [7L, null],
                [8L, "{\"n\": -9007199254740993}"],
                [9L, "{\"n\": \" 12 \"}"],
                [10L, "{\"n\": \"0x10\"}"],
                [11L, "{\"n\": \"1_000\"}"],
                [12L, "{\"n\": 5.00000000000000000000000000000000001}"]);
    }

    // ORML-522: string members at the edges of what PostgreSQL reads into numeric (131072 digits before the point, 16383 after it,
    // an exponent, leading zeros that do not count), and JSON numbers of an exponent a double cannot hold. A member PostgreSQL
    // cannot read is a missing value on both engines.
    private static string Zeros(int count) => new('0', count);

    private static string Member(string text) => "{\"n\": \"" + text + "\"}";

    private sealed class Extremes : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("ce_ext", t => t
                .Column("id", ColumnType.Int64, false, true)
                .JsonbColumn("doc"))
            .InsertData("ce_ext", ["id", "doc"],
                [1L, Member("1e20000")],
                [2L, Member("1e131071")],
                [3L, Member("1e131072")],
                [4L, Member("1e-16383")],
                [5L, Member("1e-16384")],
                [6L, Member("0e1073741823")],
                [7L, Member("0.5e10001")],
                [8L, Member(Zeros(200_000) + "5")],
                [9L, Member("0." + Zeros(16_382) + "1")],
                [10L, Member("0." + Zeros(16_383) + "1")],
                [11L, Member("1." + Zeros(16_383))],
                [12L, Member("1." + Zeros(16_384))],
                [13L, Member("1" + Zeros(131_071))],
                [14L, Member("1" + Zeros(131_072))],
                [15L, "{\"n\": 1e-5000}"],
                [16L, "{\"n\": 1e20000}"]);
    }

    // A whole number in 0o that PostgreSQL reads (about 10^90308) and one in 0x of more than 131072 decimal digits, which it does not.
    private sealed class Radix : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("ce_radix", t => t
                .Column("id", ColumnType.Int64, false, true)
                .JsonbColumn("doc"))
            .InsertData("ce_radix", ["id", "doc"],
                [1L, Member("0o" + new string('7', 100_000))],
                [2L, Member("0x" + new string('f', 110_000))]);
    }

    // Doubles of every magnitude: SQLite writes the text of a very small or very large real with an exponent.
    private sealed class Reals : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("ce_real", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("x", ColumnType.Double))
            .InsertData("ce_real", ["id", "x"],
                [1L, 0.00001],
                [2L, 1e20],
                [3L, 0.25],
                [4L, 9.5],
                [5L, 1e30],
                [6L, 1e-30],
                [7L, null],
                [8L, -1e20],
                [9L, -0.00001]);
    }

    private static readonly MigrationContribution ExtremeTable = MigrationContribution.For<Extremes>("0005_ce_ext", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution RadixTable = MigrationContribution.For<Radix>("0006_ce_radix", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution RealTable = MigrationContribution.For<Reals>("0004_ce_real", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution BigTable = MigrationContribution.For<Big>("0003_ce_big", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution RowsTable = MigrationContribution.For<Rows>("0001_ce_rows", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution OddTable = MigrationContribution.For<Odd>("0002_ce_odd", Reversibility.Reversible, overridesDown: false);

    private static ColumnValue C(string name) => ColumnValue.Column(name);

    private static ColumnValue T(string text) => ColumnValue.Text(text);

    private static ColumnValue I(long number) => ColumnValue.Integer(number);

    public async Task RunAsync()
    {
        await MigrationRunner.RunAsync(db.DataSource, db.Provider, [RowsTable, OddTable, BigTable, RealTable, ExtremeTable, RadixTable]);

        await ComparisonsAsync();
        await NullLogicAsync();
        await ListAndCombinationsAsync();
        await FunctionsAsync();
        await JsonKeysAsync();
        await BigJsonNumbersAsync();
        await ExtremeJsonNumbersAsync();
        await RealsAsync();
        await TypedLiteralsAsync();
        await HostileTextAsync();
        await DeleteAsync();
    }

    private async Task<long[]> IdsAsync(ColumnPredicate predicate, string table = "ce_rows")
    {
        var select = new Select(
            [new ColumnRef("id")],
            new TableRef(table),
            new Where(NodeList.Of([predicate.ToNode()])),
            new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
        return (await db.RowsAsync(select, r => r.GetInt64(0))).ToArray();
    }

    private async Task Expect(long[] expected, ColumnPredicate predicate, string because)
    {
        var actual = await IdsAsync(predicate);
        Assert.True(expected.SequenceEqual(actual), $"{engine}: {because}: expected [{string.Join(",", expected)}] but the engine chose [{string.Join(",", actual)}] for {predicate}");
    }

    private async Task ComparisonsAsync()
    {
        await Expect([2], ColumnPredicate.Equal(C("name"), T("beta")), "equal");
        await Expect([1, 4, 5, 6], ColumnPredicate.NotEqual(C("name"), T("beta")), "not equal drops the row with no name");
        await Expect([1, 4, 6], ColumnPredicate.Less(C("rank"), I(7)), "less");
        await Expect([1, 4, 5, 6], ColumnPredicate.LessOrEqual(C("rank"), I(7)), "less or equal");
        await Expect([2, 5], ColumnPredicate.Greater(C("rank"), I(5)), "greater");
        await Expect([1, 2, 5, 6], ColumnPredicate.GreaterOrEqual(C("rank"), I(5)), "greater or equal");
        await Expect([4, 6], ColumnPredicate.Equal(C("name"), C("other")), "a column against a column");
        await Expect([2, 4, 6], ColumnPredicate.Less(ColumnValue.Decimal(9.5m), C("price")), "a decimal literal on the left of a decimal column: 9.5 < 10.25");
        await Expect([1, 5], ColumnPredicate.Less(C("price"), ColumnValue.Decimal(10m)), "a decimal column against a decimal literal");
        await Expect([6], ColumnPredicate.Equal(C("price"), ColumnValue.Decimal(10m)), "10.00 equals 10 as numbers");
        await Expect([2], ColumnPredicate.Equal(C("price"), ColumnValue.Decimal(10.25m)), "10.25 equals 10.25");
        await Expect([1, 5], ColumnPredicate.Equal(C("ident"), ColumnValue.Uuid(FirstId)), "a uuid");
        await Expect([1, 5], ColumnPredicate.Less(C("at"), ColumnValue.Timestamp(new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc))), "a moment");
        await Expect([1, 5], ColumnPredicate.Less(C("at"), ColumnValue.Timestamp(new DateTimeOffset(2024, 3, 1, 1, 0, 0, TimeSpan.FromHours(1)))), "a moment with an offset");
        await Expect([1, 4, 6], ColumnPredicate.Equal(C("active"), ColumnValue.Bool(true)), "a flag");
        await Expect([2, 5], ColumnPredicate.NotEqual(C("active"), ColumnValue.Bool(true)), "a flag, not equal");
    }

    private async Task NullLogicAsync()
    {
        await Expect([3], ColumnPredicate.IsNull(C("name")), "is null");
        await Expect([1, 2, 4, 5, 6], ColumnPredicate.IsNotNull(C("name")), "is not null");
        await Expect([1, 4, 5, 6], ColumnPredicate.Not(ColumnPredicate.Equal(C("name"), T("beta"))), "not of an unknown stays unknown");
        await Expect([1, 2, 4, 5, 6], ColumnPredicate.Not(ColumnPredicate.IsNull(C("name"))), "not of is null");
        await Expect([3], ColumnPredicate.IsNull(ColumnValue.Coalesce(C("rank"), ColumnValue.NullLiteral())), "the null literal inside a function");
    }

    private async Task ListAndCombinationsAsync()
    {
        await Expect([1, 2, 6], ColumnPredicate.In(C("rank"), I(5), I(10)), "in over numbers drops the row with no rank");
        await Expect([1, 2], ColumnPredicate.In(C("name"), T("Alpha"), T("beta")), "in over text");
        await Expect([4, 5], ColumnPredicate.Not(ColumnPredicate.In(C("rank"), I(5), I(10))), "not in");
        await Expect([1, 6], ColumnPredicate.And(ColumnPredicate.Greater(C("rank"), I(0)), ColumnPredicate.Equal(C("active"), ColumnValue.Bool(true))), "and");
        await Expect([2, 3], ColumnPredicate.Or(ColumnPredicate.Equal(C("name"), T("beta")), ColumnPredicate.IsNull(C("rank"))), "or");
        await Expect([1, 2, 6], (ColumnPredicate.Equal(C("rank"), I(10)) | ColumnPredicate.Equal(C("rank"), I(5))) & !ColumnPredicate.IsNull(C("name")), "operators");
        await Expect([1, 2, 3, 4, 5, 6], ColumnPredicate.Always(), "always");
        await Expect([1, 6], ColumnPredicate.And(ColumnPredicate.Equal(C("rank"), I(5)), ColumnPredicate.Equal(C("active"), ColumnValue.Bool(true)), ColumnPredicate.IsNotNull(C("other"))), "and of three");
        await Expect([2, 5], ColumnPredicate.Or(ColumnPredicate.Equal(C("rank"), I(10)), ColumnPredicate.Equal(C("rank"), I(7)), ColumnPredicate.Equal(C("rank"), I(99))), "or of three");
    }

    private async Task FunctionsAsync()
    {
        await Expect([1], ColumnPredicate.Equal(ColumnValue.Lower(C("name")), T("alpha")), "lower of ASCII text");
        await Expect([1, 2, 4, 5], ColumnPredicate.Greater(ColumnValue.Length(C("name")), I(1)), "length");
        await Expect([5], ColumnPredicate.Equal(ColumnValue.Length(C("name")), I(2)), "length counts characters, not bytes");
        await Expect([3], ColumnPredicate.Equal(ColumnValue.Coalesce(C("name"), C("other"), T("none")), T("gamma")), "coalesce takes the first value");
        await Expect([2], ColumnPredicate.Equal(ColumnValue.Coalesce(C("other"), C("name")), T("beta")), "coalesce falls through a missing value");
        await Expect([3], ColumnPredicate.Equal(ColumnValue.Coalesce(C("name"), T("?")), T("?")), "coalesce ends in a literal");
        await Expect([1, 2, 3, 4, 5, 6], ColumnPredicate.Less(ColumnValue.Timestamp(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)), ColumnValue.Now()), "now is after the year 2000");
        await Expect([], ColumnPredicate.Greater(ColumnValue.Timestamp(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)), ColumnValue.Now()), "now is not before it");

        // Q9: lower() folds ASCII letters on SQLite; PostgreSQL folds by the database's locale, so a C locale does not either.
        var folded = await IdsAsync(ColumnPredicate.Equal(ColumnValue.Lower(C("name")), T("äö")));
        if (engine == "sqlite") Assert.Empty(folded);
        else Assert.True(folded.Length == 0 || folded.SequenceEqual([5L]), "PostgreSQL folds non-ASCII letters by its locale only");
    }

    private async Task JsonKeysAsync()
    {
        var text = (string key) => ColumnValue.JsonKeyValue("doc", new JsonKey(key));
        await Expect([1], ColumnPredicate.Equal(text("s"), T("x")), "a text member");
        await Expect([4], ColumnPredicate.Equal(text("s"), T("it's")), "a text member with a quote");
        await Expect([2, 5], ColumnPredicate.Greater(ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number), I(5)), "a number member, 20 and 7 beat 5, text does not");
        await Expect([1, 4, 5], ColumnPredicate.Less(ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number), I(10)), "a number member against a whole number");

        // A decimal literal compares as a number whatever the other side is, on both engines (SQLite writes the comparison over
        // the text of both sides under the decimal collation): a JSON number, a function, a coalesce over a decimal column.
        var against = ColumnPredicate.Less(ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number), ColumnValue.Decimal(10.5m));
        await Expect([1, 4, 5], against, "a number member against a decimal literal");
        await Expect([1, 2, 4], ColumnPredicate.Greater(ColumnValue.Length(C("name")), ColumnValue.Decimal(3.5m)), "a function against a decimal literal");
        await Expect([1, 4, 5, 6], ColumnPredicate.Less(ColumnValue.Coalesce(C("rank"), I(10)), ColumnValue.Decimal(9.5m)), "a coalesce over an integer column against a decimal literal");
        await Expect([1, 2, 4, 6], ColumnPredicate.Greater(ColumnValue.Coalesce(C("price"), ColumnValue.Decimal(0m)), I(5)), "a coalesce over a decimal column and a literal against an integer");
        await Expect([1, 5], ColumnPredicate.In(ColumnValue.Length(C("name")), ColumnValue.Decimal(5m), ColumnValue.Decimal(2m)), "in over decimal literals");
        await Expect([1, 2, 4], ColumnPredicate.In(C("price"), ColumnValue.Decimal(9.5m), ColumnValue.Decimal(10.25m), ColumnValue.Decimal(100m)), "in over decimal literals against a decimal column");
        await Expect([1, 5, 6], ColumnPredicate.Less(C("price"), ColumnValue.Decimal(10.1m)), "a decimal column against a decimal literal with a scale of its own");
        await Expect([1, 4], ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey("b"), JsonValueOrder.Boolean), ColumnValue.Bool(true)), "a flag member");
        await Expect([3, 5, 6], ColumnPredicate.IsNull(text("s")), "a member that is missing, and a document that is missing");
        await Expect([1, 2, 3, 4, 5, 6], ColumnPredicate.IsNull(text("nothing here")), "a member no document holds");
    }

    // A JSON number read for a comparison with a decimal literal is exact on both engines, beyond 2^53 and beyond the
    // digits of a decimal, whatever the exponent it was written with, and a member that is no number is a missing value.
    private async Task BigJsonNumbersAsync()
    {
        async Task Same(long[] expected, ColumnPredicate predicate, string because)
        {
            var actual = await IdsAsync(predicate, "ce_big");
            Assert.True(expected.SequenceEqual(actual), $"{engine}: {because}: expected [{string.Join(",", expected)}] but the engine chose [{string.Join(",", actual)}] for {predicate}");
        }

        ColumnValue N() => ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number);
        await Same([1], ColumnPredicate.Equal(N(), ColumnValue.Decimal(9007199254740993m)), "a whole number beyond 2^53 equals itself");
        await Same([2], ColumnPredicate.Equal(N(), ColumnValue.Decimal(9007199254740992m)), "and not its neighbour");
        await Same([1, 3, 4], ColumnPredicate.Greater(N(), ColumnValue.Decimal(9007199254740992m)), "greater than the neighbour below");
        await Same([8], ColumnPredicate.Less(N(), ColumnValue.Decimal(-9007199254740992m)), "a negative number beyond 2^53");
        await Same([3], ColumnPredicate.Equal(N(), ColumnValue.Decimal(12345678901234567890m)), "twenty digits");
        await Same([4], ColumnPredicate.Greater(N(), ColumnValue.Decimal(decimal.MaxValue)), "a number longer than the digits of a decimal");
        await Same([6, 11], ColumnPredicate.Equal(N(), ColumnValue.Decimal(1000m)), "a number written with an exponent, and a string that PostgreSQL reads as 1000");
        await Same([9], ColumnPredicate.Equal(N(), ColumnValue.Decimal(12m)), "a string with spaces around a number");
        await Same([10], ColumnPredicate.Equal(N(), ColumnValue.Decimal(16m)), "a string in hexadecimal");
        await Same([2, 6, 8, 9, 10, 11, 12], ColumnPredicate.Less(N(), ColumnValue.Decimal(9007199254740993m)), "below, the member that is no number and the missing document are not rows");
        await Same([1, 2, 3, 4, 6, 8, 9, 10, 11, 12], ColumnPredicate.IsNotNull(N()), "a member that is no number reads as missing");
        await Same([5, 7], ColumnPredicate.IsNull(N()), "a member that is no number, and a missing document, read as missing");
        await Same([], ColumnPredicate.Equal(N(), ColumnValue.Decimal(5m)), "5.000...01 is not 5");
        await Same([12], ColumnPredicate.And(ColumnPredicate.Greater(N(), ColumnValue.Decimal(5m)), ColumnPredicate.Less(N(), ColumnValue.Decimal(5.0001m))), "but it is above 5");

        // F-16: the same reads inside a function that carries the decimal, at any depth, and inside a list.
        ColumnValue Defaulted() => ColumnValue.Coalesce(N(), ColumnValue.Decimal(0m));
        await Same([1], ColumnPredicate.Equal(Defaulted(), ColumnValue.Decimal(9007199254740993m)), "a coalesced read beyond 2^53");
        await Same([2], ColumnPredicate.Equal(Defaulted(), ColumnValue.Decimal(9007199254740992m)), "a coalesced read, the neighbour");
        await Same([8], ColumnPredicate.Equal(Defaulted(), ColumnValue.Decimal(-9007199254740993m)), "a coalesced negative beyond 2^53");
        await Same([3], ColumnPredicate.Equal(Defaulted(), ColumnValue.Decimal(12345678901234567890m)), "a coalesced twenty digits");
        await Same([4], ColumnPredicate.Greater(Defaulted(), ColumnValue.Decimal(decimal.MaxValue)), "a coalesced number beyond a decimal");
        await Same([], ColumnPredicate.Equal(Defaulted(), ColumnValue.Decimal(5m)), "a coalesced 5.000...01 is not 5");
        await Same([5, 7], ColumnPredicate.Equal(Defaulted(), ColumnValue.Decimal(0m)), "the default of a member that is no number and of a missing document");
        await Same([1, 2], ColumnPredicate.In(Defaulted(), ColumnValue.Decimal(9007199254740993m), ColumnValue.Decimal(9007199254740992m)), "a coalesced read in decimals");
        await Same([1], ColumnPredicate.In(ColumnValue.Decimal(9007199254740993m), Defaulted(), ColumnValue.Integer(3)), "a decimal in a list of a coalesced read");
        await Same([1, 2], ColumnPredicate.In(N(), ColumnValue.Decimal(9007199254740993m), ColumnValue.Decimal(9007199254740992m)), "a read in decimals");
        await Same([1], ColumnPredicate.In(ColumnValue.Decimal(9007199254740993m), N(), ColumnValue.Integer(3)), "a decimal in a list of reads");
        await Same([1], ColumnPredicate.Equal(ColumnValue.Coalesce(ColumnValue.Coalesce(N(), ColumnValue.Integer(0)), ColumnValue.Integer(1)), ColumnValue.Decimal(9007199254740993m)), "a read two functions deep, the decimal on the other side");
        await Same([1], ColumnPredicate.Equal(ColumnValue.Coalesce(N(), ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number)), ColumnValue.Decimal(9007199254740993m)), "a coalesce of two reads");
    }

    // ORML-522: a string member read as a number at the limits of numeric selects the same rows on both engines, and the rows are
    // written here once, so the two engines are held to one answer.
    private async Task ExtremeJsonNumbersAsync()
    {
        async Task Same(long[] expected, ColumnPredicate predicate, string because, string table = "ce_ext")
        {
            var actual = await IdsAsync(predicate, table);
            Assert.True(expected.SequenceEqual(actual), $"{engine}: {because}: expected [{string.Join(",", expected)}] but the engine chose [{string.Join(",", actual)}] for {predicate}");
        }

        ColumnValue N() => ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number);
        await Same([3, 5, 10, 12, 14], ColumnPredicate.IsNull(N()), "a member beyond 131072 digits or 16383 of scale is a missing value");
        await Same([1, 2, 7, 13, 16], ColumnPredicate.Greater(N(), ColumnValue.Decimal(5m)), "beyond the old exponent cap, above 5, and the leading zeros are free");
        await Same([8], ColumnPredicate.Equal(N(), ColumnValue.Decimal(5m)), "two hundred thousand leading zeros and a 5");
        await Same([4, 6, 9, 11, 15], ColumnPredicate.Less(N(), ColumnValue.Decimal(5m)), "below 5, a zero with a huge exponent and the smallest scale included");
        await Same([6], ColumnPredicate.Equal(N(), ColumnValue.Decimal(0m)), "a zero written with the largest exponent");
        await Same([11], ColumnPredicate.Equal(N(), ColumnValue.Decimal(1m)), "1 written with 16383 zeros of scale");
        await Same([4, 6, 9, 15], ColumnPredicate.Less(N(), ColumnValue.Decimal(1m)), "below 1");
        await Same([1, 2, 4, 7, 8, 9, 11, 13, 15, 16], ColumnPredicate.Greater(N(), ColumnValue.Decimal(0m)), "above 0");
        await Same([4, 6, 9, 15], ColumnPredicate.Less(N(), ColumnValue.Decimal(0.0000000000000000000000000001m)), "below the smallest decimal");
        await Same([1, 2, 7, 13, 16], ColumnPredicate.Greater(N(), ColumnValue.Decimal(decimal.MaxValue)), "above the largest decimal");
        await Same([8, 11], ColumnPredicate.In(N(), ColumnValue.Decimal(1m), ColumnValue.Decimal(5m)), "in over decimals");
        await Same([3, 5, 10, 12, 14], ColumnPredicate.Equal(ColumnValue.Coalesce(N(), ColumnValue.Decimal(7m)), ColumnValue.Decimal(7m)), "a coalesced member that PostgreSQL cannot read is the default");
        await Same([1, 2, 7, 13, 16], ColumnPredicate.Greater(ColumnValue.Coalesce(N(), ColumnValue.Decimal(0m)), ColumnValue.Decimal(5m)), "a coalesced read above 5");

        await Same([1], ColumnPredicate.Greater(N(), ColumnValue.Decimal(5m)), "an 0o spelling below 10^131072 is a number, a 0x of 110000 digits is none", "ce_radix");
        await Same([2], ColumnPredicate.IsNull(N()), "a 0x spelling of more than 131072 digits is a missing value", "ce_radix");
    }

    // A double against a decimal literal, whatever its magnitude: on SQLite the text of a double of 1e-5 or 1e20 has an
    // exponent, which the decimal collation reads as the number it spells.
    private async Task RealsAsync()
    {
        async Task Same(long[] expected, ColumnPredicate predicate, string because)
        {
            var actual = await IdsAsync(predicate, "ce_real");
            Assert.True(expected.SequenceEqual(actual), $"{engine}: {because}: expected [{string.Join(",", expected)}] but the engine chose [{string.Join(",", actual)}] for {predicate}");
        }

        var x = ColumnValue.Column("x");
        await Same([1, 3, 6, 8, 9], ColumnPredicate.Less(x, ColumnValue.Decimal(0.5m)), "small and negative doubles are below a half");
        await Same([2, 4, 5], ColumnPredicate.Greater(x, ColumnValue.Decimal(0.5m)), "large doubles are above a half, and 1e20 is not text order");
        await Same([2, 5], ColumnPredicate.Greater(x, ColumnValue.Decimal(9.5m)), "above 9.5");
        await Same([4], ColumnPredicate.Equal(x, ColumnValue.Decimal(9.5m)), "9.5 equals 9.5");
        await Same([1, 6, 9], ColumnPredicate.And(ColumnPredicate.Less(x, ColumnValue.Decimal(0.00002m)), ColumnPredicate.Greater(x, ColumnValue.Decimal(-0.00002m))), "a band around zero");
        await Same([5], ColumnPredicate.Less(ColumnValue.Decimal(79228162514264337593543950335m), x), "above the largest decimal, 1e30 only");
        await Same([], ColumnPredicate.Less(x, ColumnValue.Decimal(-79228162514264337593543950335m)), "no double is below the smallest decimal");
    }

    private async Task TypedLiteralsAsync()
    {
        await Expect([1, 2, 3, 4, 5, 6], ColumnPredicate.Always(), "every row");
        await Expect([3], ColumnPredicate.IsNull(C("price")), "a decimal that is missing");
    }

    private async Task HostileTextAsync()
    {
        var hostile = "'; DROP TABLE ce_rows; --";
        var backslash = "a\\'b";
        await db.ExecuteAsync(new Insert(
            new TableRef("ce_rows"),
            [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("other")],
            [new ValuesRow([new Param(0, 7L), new Param(1, hostile), new Param(2, backslash)])]));

        await Expect([7], ColumnPredicate.Equal(C("name"), T(hostile)), "hostile text is data");
        await Expect([7], ColumnPredicate.Equal(C("other"), T(backslash)), "a backslash is data");
        await Expect([7], ColumnPredicate.Greater(ColumnValue.Length(C("name")), I(20)), "the hostile row is still a row");
        Assert.Equal(7L, await db.ScalarAsync<long>(new Select([new Call(Fn.Count, [new Star()])], new TableRef("ce_rows"))));

        Assert.Equal(new long[] { 2 }, await IdsAsync(ColumnPredicate.IsNull(C("we\"ird")), "ce_odd"));
        Assert.Equal(new long[] { 1 }, await IdsAsync(ColumnPredicate.Equal(C("we\"ird"), T("x")), "ce_odd"));
    }

    private async Task DeleteAsync()
    {
        var removed = await db.ExecuteAsync(new Delete(
            new TableRef("ce_rows"),
            new Where(NodeList.Of([ColumnPredicate.Or(ColumnPredicate.IsNull(C("name")), ColumnPredicate.Greater(C("rank"), I(9))).ToNode()]))));

        Assert.Equal(2, removed);
        Assert.Equal(new long[] { 1, 4, 5, 6, 7 }, await IdsAsync(ColumnPredicate.Always()));
    }
}
