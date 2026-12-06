using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-279 on the Unit tier: what the builder records and what both serializers write for it, with no engine. The same
// statements run on real SQLite and PostgreSQL in the Integration tier.
public sealed class PartialIndexBuilderTests
{
    public static TheoryData<string> Providers => new() { PostgresProvider.Instance.Id, SqliteProvider.Instance.Id };

    private static ISqlProvider Provider(string id) =>
        id == PostgresProvider.Instance.Id ? PostgresProvider.Instance : SqliteProvider.Instance;

    private static MigrationBuilder Builder(ISqlProvider provider) => new(provider);

    private static string Text(MigrationBuilder builder, ISqlProvider provider) => Assert.Single(builder.Render(provider));

    private sealed class Partial : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateUniqueIndex("uq_live", "t", ["a"], IndexCondition.Null("deleted_at"));
    }

    // A provider that holds every capability of PostgreSQL except partial indexes.
    private sealed class NoPartialIndexes : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => _inner.Id;

        public CapabilitySet Capabilities => _inner.Capabilities.With(Capability.PartialIndex, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Task StampActorAsync(System.Data.Common.DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            _inner.StampActorAsync(connection, actor, ct);
    }

    [Theory(DisplayName = "a unique index over columns and a filter renders the filter as its WHERE on both providers")]
    [MemberData(nameof(Providers))]
    public void Unique_over_columns_renders_where(string id)
    {
        var provider = Provider(id);
        var builder = Builder(provider).CreateUniqueIndex("uq_live", "t", ["a", "b"], IndexCondition.Null("deleted_at"));

        Assert.Equal(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"uq_live\" ON \"t\" (\"a\", \"b\") WHERE \"deleted_at\" IS NULL",
            Text(builder, provider));
    }

    [Theory(DisplayName = "a plain index over columns and a filter renders the filter and no UNIQUE on both providers")]
    [MemberData(nameof(Providers))]
    public void Plain_over_columns_renders_where(string id)
    {
        var provider = Provider(id);
        var builder = Builder(provider).CreateIndex("ix_open", "t", ["a"], IndexCondition.NotNull("closed_at"));

        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix_open\" ON \"t\" (\"a\") WHERE \"closed_at\" IS NOT NULL",
            Text(builder, provider));
    }

    [Theory(DisplayName = "an index over terms keeps the direction and the lowered term and renders the filter, plain and unique")]
    [MemberData(nameof(Providers))]
    public void Terms_render_with_filter(string id)
    {
        var provider = Provider(id);
        IndexTerm[] terms = [IndexTerm.LowerOf("name"), IndexTerm.Desc("rank")];
        var filter = IndexCondition.Of("kind", IndexFilterOp.Equal, "user");

        var plain = Text(Builder(provider).CreateIndex("ix", "t", terms, filter), provider);
        var unique = Text(Builder(provider).CreateUniqueIndex("uq", "t", terms, filter), provider);

        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" (lower(\"name\"), \"rank\" DESC) WHERE \"kind\" = 'user'", plain);
        Assert.Equal(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"uq\" ON \"t\" (lower(\"name\"), \"rank\" DESC) WHERE \"kind\" = 'user'", unique);
    }

    [Theory(DisplayName = "several conditions are AND-combined in the order given, with text, number and flag values as typed literals")]
    [MemberData(nameof(Providers))]
    public void Several_conditions_are_anded(string id)
    {
        var provider = Provider(id);
        var builder = Builder(provider).CreateUniqueIndex(
            "uq", "t", ["a"],
            IndexCondition.Of("status", IndexFilterOp.Equal, "open"),
            IndexCondition.Of("rank", IndexFilterOp.Less, 5L),
            IndexCondition.Of("live", IndexFilterOp.Equal, true));

        // ORML-353 (D2): SQLite writes a flag as 1, as the word true can name a column there; PostgreSQL keeps it.
        var flag = id == "sqlite" ? "1" : "true";
        Assert.Equal(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"uq\" ON \"t\" (\"a\") "
            + "WHERE \"status\" = 'open' AND \"rank\" < 5 AND \"live\" = " + flag,
            Text(builder, provider));
    }

    [Theory(DisplayName = "each filter operator renders its own comparison")]
    [InlineData(IndexFilterOp.Equal, "=")]
    [InlineData(IndexFilterOp.NotEqual, "<>")]
    [InlineData(IndexFilterOp.Less, "<")]
    [InlineData(IndexFilterOp.LessOrEqual, "<=")]
    [InlineData(IndexFilterOp.Greater, ">")]
    [InlineData(IndexFilterOp.GreaterOrEqual, ">=")]
    public void Each_operator_renders(IndexFilterOp op, string symbol)
    {
        var builder = Builder(PostgresProvider.Instance).CreateIndex("ix", "t", ["a"], IndexCondition.Of("n", op, 7L));

        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" (\"a\") WHERE \"n\" " + symbol + " 7",
            Text(builder, PostgresProvider.Instance));
    }

    [Theory(DisplayName = "a text value with a quote is one escaped literal, never SQL text")]
    [MemberData(nameof(Providers))]
    public void Quote_in_text_is_escaped(string id)
    {
        var provider = Provider(id);
        var builder = Builder(provider).CreateIndex("ix", "t", ["a"], IndexCondition.Of("note", IndexFilterOp.Equal, "x'; DROP TABLE t; --"));

        Assert.EndsWith("WHERE \"note\" = 'x''; DROP TABLE t; --'", Text(builder, provider));
    }

    [Fact(DisplayName = "the filter is part of the node: the same call twice is the same index, another filter or none is not")]
    public void Filter_is_part_of_the_node()
    {
        MigrationBuilder Make(params IndexCondition[] filter) =>
            Builder(PostgresProvider.Instance).CreateUniqueIndex("uq", "t", ["a"], filter);

        var same = Make(IndexCondition.Null("d"));
        Assert.Equal(same.Nodes[0], Make(IndexCondition.Null("d")).Nodes[0]);
        Assert.NotEqual(same.Nodes[0], Make(IndexCondition.NotNull("d")).Nodes[0]);
        Assert.NotEqual(same.Nodes[0], Make(IndexCondition.Null("d"), IndexCondition.Null("e")).Nodes[0]);
        Assert.NotEqual(same.Nodes[0], Builder(PostgresProvider.Instance).CreateUniqueIndex("uq", "t", "a").Nodes[0]);
        Assert.NotNull(Assert.IsType<CreateIndex>(same.Nodes[0]).Where);
        Assert.True(Assert.IsType<CreateIndex>(same.Nodes[0]).Unique);
    }

    [Fact(DisplayName = "a partial index is Reversible, its derived inverse is a DropIndex of the same name, and the derived Down renders it")]
    public void Inverse_stays_a_drop_index()
    {
        var create = Assert.Single(Builder(PostgresProvider.Instance)
            .CreateUniqueIndex("uq_live", "t", ["a"], IndexCondition.Null("deleted_at")).Nodes);

        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(create));
        Assert.Equal(new DropIndex("uq_live"), MigrationOps.Inverse(create));

        var down = new MigrationBuilder(PostgresProvider.Instance);
        new Partial().Down(down);
        Assert.Equal("DROP INDEX IF EXISTS \"uq_live\"", Text(down, PostgresProvider.Instance));
    }

    [Fact(DisplayName = "a provider without partial indexes refuses the filtered index by capability, naming the table and the index, and still renders the plain one")]
    public void Provider_without_partial_indexes_refuses()
    {
        var provider = new NoPartialIndexes();

        var refusal = Assert.Throws<CapabilityNotSupportedException>(() =>
            Builder(provider).CreateUniqueIndex("uq_live", "t", ["a"], IndexCondition.Null("deleted_at")).Render(provider));

        Assert.Contains("PartialIndex", refusal.Message);
        Assert.Contains("uq_live", refusal.Message);
        Assert.Contains("\"t\"", refusal.Message.Replace("'t'", "\"t\""));
        Assert.Single(Builder(provider).CreateUniqueIndex("uq_live", "t", "a").Render(provider));
    }

    [Fact(DisplayName = "a plan that holds a filtered index is refused as a whole before any statement of it is handed out")]
    public void Plan_with_filtered_index_is_refused_whole()
    {
        var provider = new NoPartialIndexes();
        var plan = MigrationContribution.Of(
            "0001_partial", Reversibility.Reversible,
            [
                new CreateTable("marker", [new ColumnDef("x", new TypeRef(ColumnType.Int32))]),
                Assert.Single(Builder(provider).CreateIndex("ix", "marker", ["x"], IndexCondition.NotNull("x")).Nodes),
            ]);

        Assert.Throws<CapabilityNotSupportedException>(() => plan.Render(provider));
    }

    [Fact(DisplayName = "a null filter, an empty filter, and a null key are refused at the call and record nothing")]
    public void Missing_pieces_are_refused()
    {
        var builder = Builder(PostgresProvider.Instance);
        IndexCondition[] none = [];

        Assert.Equal("filter", Assert.Throws<ArgumentNullException>(() => builder.CreateIndex("ix", "t", ["a"], null!)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentNullException>(() => builder.CreateUniqueIndex("ix", "t", ["a"], null!)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentNullException>(() => builder.CreateIndex("ix", "t", [IndexTerm.Asc("a")], null!)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentNullException>(() => builder.CreateUniqueIndex("ix", "t", [IndexTerm.Asc("a")], null!)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentException>(() => builder.CreateIndex("ix", "t", ["a"], none)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentException>(() => builder.CreateUniqueIndex("ix", "t", ["a"], none)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentException>(() => builder.CreateIndex("ix", "t", [IndexTerm.Asc("a")], none)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentException>(() => builder.CreateUniqueIndex("ix", "t", [IndexTerm.Asc("a")], none)).ParamName);
        Assert.Equal("columns", Assert.Throws<ArgumentNullException>(() => builder.CreateIndex("ix", "t", (string[])null!, IndexCondition.Null("d"))).ParamName);
        Assert.Equal("columns", Assert.Throws<ArgumentNullException>(() => builder.CreateUniqueIndex("ix", "t", (string[])null!, IndexCondition.Null("d"))).ParamName);
        Assert.Equal("terms", Assert.Throws<ArgumentNullException>(() => builder.CreateIndex("ix", "t", (IndexTerm[])null!, IndexCondition.Null("d"))).ParamName);
        Assert.Equal("terms", Assert.Throws<ArgumentNullException>(() => builder.CreateUniqueIndex("ix", "t", (IndexTerm[])null!, IndexCondition.Null("d"))).ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "a condition value that is not text, a number or a flag is refused at the call, and an earlier good condition leaves nothing behind")]
    public void Unsupported_value_is_refused()
    {
        var builder = Builder(PostgresProvider.Instance);
        var good = IndexCondition.NotNull("d");

        Assert.Throws<ArgumentException>(() => builder.CreateIndex("ix", "t", ["a"], good, new IndexCondition("r", IndexFilterOp.Equal, 1.5)));
        Assert.Throws<ArgumentException>(() => builder.CreateUniqueIndex("ix", "t", ["a"], good, new IndexCondition("r", IndexFilterOp.Less, null)));
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "calls that have no filter keep binding to the overloads they always had: a list, an array and a term list, and nothing is filtered")]
    public void Existing_calls_keep_their_meaning()
    {
        var provider = PostgresProvider.Instance;
        string[] columns = ["a", "b"];
        IndexTerm[] terms = [IndexTerm.Asc("a"), IndexTerm.Desc("b")];

        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"i\" ON \"t\" (\"a\", \"b\")", Text(Builder(provider).CreateIndex("i", "t", "a", "b"), provider));
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"i\" ON \"t\" (\"a\", \"b\")", Text(Builder(provider).CreateIndex("i", "t", columns), provider));
        Assert.Equal(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"i\" ON \"t\" (\"a\", \"b\")", Text(Builder(provider).CreateUniqueIndex("i", "t", columns), provider));
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"i\" ON \"t\" (\"a\", \"b\" DESC)", Text(Builder(provider).CreateIndex("i", "t", terms), provider));
        Assert.Equal(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"i\" ON \"t\" (\"a\", \"b\" DESC)", Text(Builder(provider).CreateUniqueIndex("i", "t", terms), provider));
        Assert.All(
            [
                Builder(provider).CreateIndex("i", "t", columns).Nodes[0],
                Builder(provider).CreateUniqueIndex("i", "t", terms).Nodes[0],
            ],
            node => Assert.Null(Assert.IsType<CreateIndex>(node).Where));
    }

    private static void Add(MigrationBuilder b, string name, bool unique, bool terms, params IndexCondition[] filter)
    {
        if (terms)
        {
            IndexTerm[] key = [IndexTerm.Asc("a")];
            if (unique) b.CreateUniqueIndex(name, "t", key, filter); else b.CreateIndex(name, "t", key, filter);
        }
        else
        {
            string[] key = ["a"];
            if (unique) b.CreateUniqueIndex(name, "t", key, filter); else b.CreateIndex(name, "t", key, filter);
        }
    }

    [Theory(DisplayName = "a condition with no column or an undefined operator is refused by name at every filtered overload, naming the index and the position of the condition")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Bad_condition_names_the_index_and_the_position(bool unique, bool terms)
    {
        var builder = Builder(PostgresProvider.Instance);
        var good = IndexCondition.NotNull("d");

        var noColumn = Assert.Throws<ArgumentException>(() => Add(builder, "ix_one", unique, terms, default(IndexCondition)));
        var nullColumn = Assert.Throws<ArgumentException>(() => Add(builder, "ix_two", unique, terms, good, IndexCondition.Null(null!)));
        var emptyColumn = Assert.Throws<ArgumentException>(() => Add(builder, "ix_three", unique, terms, good, good, IndexCondition.Null("")));
        var undefined = Assert.Throws<ArgumentException>(() => Add(builder, "ix_four", unique, terms, good, new IndexCondition("r", (IndexFilterOp)99, 1L)));
        var negative = Assert.Throws<ArgumentException>(() => Add(builder, "ix_five", unique, terms, new IndexCondition("r", (IndexFilterOp)(-1), 1L)));

        Assert.All([noColumn, nullColumn, emptyColumn, undefined, negative], e => Assert.Equal("filter", e.ParamName));
        Assert.Contains("'ix_one'", noColumn.Message);
        Assert.Contains("Condition 1 ", noColumn.Message);
        Assert.Contains("'ix_two'", nullColumn.Message);
        Assert.Contains("Condition 2 ", nullColumn.Message);
        Assert.Contains("'ix_three'", emptyColumn.Message);
        Assert.Contains("Condition 3 ", emptyColumn.Message);
        Assert.Contains("'ix_four'", undefined.Message);
        Assert.Contains("Condition 2 ", undefined.Message);
        Assert.Contains("undefined operator 99", undefined.Message);
        Assert.Contains("undefined operator -1", negative.Message);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "the filtered overloads carry a lower overload priority than the unfiltered ones, so a call both can bind keeps the unfiltered binding")]
    public void Filtered_overloads_have_lower_priority()
    {
        var methods = typeof(MigrationBuilder).GetMethods()
            .Where(m => m.Name is nameof(MigrationBuilder.CreateIndex) or nameof(MigrationBuilder.CreateUniqueIndex))
            .ToList();
        var priority = methods.ToDictionary(
            m => m,
            m => m.GetCustomAttribute<System.Runtime.CompilerServices.OverloadResolutionPriorityAttribute>()?.Priority);
        var filtered = methods.Where(m => m.GetParameters()[^1].ParameterType == typeof(IndexCondition[])).ToList();

        Assert.Equal(4, filtered.Count);
        // ORML-289 added the one overload that takes an IndexMethod, also at -1 (InvertedIndexTests pins it).
        var withMethod = methods.Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(IndexMethod))).ToList();
        Assert.Single(withMethod);
        Assert.Equal(9, methods.Count);
        Assert.All(filtered.Concat(withMethod), m => Assert.Equal(-1, priority[m]));
        Assert.All(methods.Except(filtered).Except(withMethod), m => Assert.Null(priority[m]));
    }
}
