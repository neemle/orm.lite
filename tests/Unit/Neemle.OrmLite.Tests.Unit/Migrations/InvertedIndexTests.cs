using System.Reflection;
using System.Runtime.CompilerServices;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sql;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-289 AC2 and AC3 on the Unit tier: the index method, the one builder overload, what PostgreSQL writes for an inverted
// index, the two capabilities and their refusal before any statement. No engine runs here.
public sealed class InvertedIndexTests
{
    private static readonly IndexMethod Json = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment);

    private static readonly IndexMethod Trigram = IndexMethod.Inverted(InvertedOperatorClass.TrigramText);

    private static string Text(MigrationBuilder builder, ISqlProvider provider) => Assert.Single(builder.Render(provider));

    private static string Pg(IndexMethod method, params IndexTerm[] terms) =>
        Text(new MigrationBuilder(PostgresProvider.Instance).CreateIndex("ix", "t", method, terms[0], terms[1..]), PostgresProvider.Instance);

    [Fact(DisplayName = "AC2 the default method is the b-tree, an inverted one names its class, and an undefined class is refused")]
    public void Method_values()
    {
        Assert.False(default(IndexMethod).IsInverted);
        Assert.Null(default(IndexMethod).OperatorClass);
        Assert.Equal(default, IndexMethod.BTree);
        Assert.True(Json.IsInverted);
        Assert.Equal(InvertedOperatorClass.JsonPathContainment, Json.OperatorClass);
        Assert.Equal(InvertedOperatorClass.TrigramText, Trigram.OperatorClass);
        Assert.NotEqual(Json, Trigram);
        Assert.Equal("operatorClass", Assert.Throws<ArgumentOutOfRangeException>(
            () => IndexMethod.Inverted((InvertedOperatorClass)9)).ParamName);
    }

    [Fact(DisplayName = "AC2 the surface is exactly the one overload at priority -1 with a struct method, no unique form and no string besides the names")]
    public void Surface()
    {
        var type = typeof(MigrationBuilder);
        var overloads = type.GetMethods().Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(IndexMethod))).ToList();

        var method = Assert.Single(overloads);
        Assert.Equal("CreateIndex", method.Name);
        // ORML-412 S9 (701.1): the overload takes a first term and the rest, so a call with no term does not compile.
        Assert.Equal(
            [typeof(string), typeof(string), typeof(IndexMethod), typeof(IndexTerm), typeof(IndexTerm[])],
            method.GetParameters().Select(p => p.ParameterType));
        Assert.Equal(["name", "table", "method", "first", "rest"], method.GetParameters().Select(p => p.Name));
        Assert.Null(method.GetParameters()[3].GetCustomAttribute<ParamArrayAttribute>());
        Assert.NotNull(method.GetParameters()[4].GetCustomAttribute<ParamArrayAttribute>());
        Assert.Equal(-1, method.GetCustomAttribute<OverloadResolutionPriorityAttribute>()!.Priority);
        Assert.True(typeof(IndexMethod).IsValueType);
        Assert.Equal(["Inverted"], typeof(IndexMethod).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(m => m.GetParameters().Length > 0 && !m.IsSpecialName && m.Name != "op_Equality" && m.Name != "op_Inequality")
            .Select(m => m.Name));
        Assert.Equal(typeof(IndexMethod), typeof(CreateIndex).GetProperty("Method")!.PropertyType);
        Assert.DoesNotContain(typeof(CreateIndex).GetConstructors().Single().GetParameters(), p => p.ParameterType == typeof(IndexMethod));
    }

    [Fact(DisplayName = "AC2 the b-tree overload writes the same text as the overload that takes terms alone")]
    public void Btree_is_byte_identical()
    {
        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var plain = Text(new MigrationBuilder(provider).CreateIndex("ix", "t", IndexTerm.Asc("a"), IndexTerm.Desc("b")), provider);
            var viaMethod = Text(new MigrationBuilder(provider).CreateIndex("ix", "t", IndexMethod.BTree, IndexTerm.Asc("a"), IndexTerm.Desc("b")), provider);

            Assert.Equal(plain, viaMethod);
            Assert.DoesNotContain("USING", viaMethod);
        }
    }

    [Theory(DisplayName = "AC2 PostgreSQL writes USING gin, the term and the operator class")]
    [InlineData(InvertedOperatorClass.JsonPathContainment, "jsonb_path_ops")]
    [InlineData(InvertedOperatorClass.TrigramText, "gin_trgm_ops")]
    public void Postgres_text(InvertedOperatorClass operatorClass, string name)
    {
        var method = IndexMethod.Inverted(operatorClass);

        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin (\"doc\" " + name + ")", Pg(method, "doc"));
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin (\"a\" " + name + ", \"b\" " + name + ")", Pg(method, "a", "b"));
        // A term that reads text is not a JSON value: only the trigram class takes it (the JSON path class refuses it by name).
        if (operatorClass != InvertedOperatorClass.TrigramText) return;
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin ((\"doc\" ->> 'k') " + name + ")",
            Pg(method, IndexTerm.JsonKeyOf("doc", "k")));
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin (lower(\"a\") " + name + ")", Pg(method, IndexTerm.LowerOf("a")));
    }

    [Fact(DisplayName = "AC2 the collation comes before the operator class, no ASC is written, and DESC and NULLS are written for the engine to refuse")]
    public void Postgres_order_words()
    {
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin (\"a\" COLLATE \"C\" gin_trgm_ops)",
            Pg(Trigram, IndexTerm.Asc("a").Collate("C")));
        Assert.DoesNotContain("ASC", Pg(Trigram, IndexTerm.Asc("a")));
        Assert.EndsWith("gin_trgm_ops DESC)", Pg(Trigram, IndexTerm.Desc("a")));
        Assert.EndsWith("gin_trgm_ops NULLS FIRST)", Pg(Trigram, IndexTerm.Asc("a").NullsFirst()));
        Assert.EndsWith("gin_trgm_ops DESC NULLS LAST)", Pg(Trigram, IndexTerm.Desc("a").NullsLast()));
    }

    [Fact(DisplayName = "AC2 a serializer with no inverted spelling refuses the method instead of writing a b-tree")]
    public void Other_serializers_refuse()
    {
        var node = new CreateIndex("ix", "t", NodeList.Of([new ColumnRef("a")])) { Method = Json };

        Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Render([node], SqliteProvider.Instance));
        Assert.Throws<NotSupportedException>(() => new SqliteSerializer().Visit(node));
    }

    [Fact(DisplayName = "AC2 the builder refuses no terms, a default term and a term that cannot be built, naming the index and the position")]
    public void Builder_refusals()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);

        // ORML-412 S9 (701.1): a term-less call no longer compiles (pinned in RoundTwoOverloadShapeTests), and a null array
        // can only be the rest now: the first term is a struct.
        Assert.Equal("rest", Assert.Throws<ArgumentNullException>(() => builder.CreateIndex("ix", "t", Json, IndexTerm.Asc("a"), null!)).ParamName);
        var missing = Assert.Throws<ArgumentException>(() => builder.CreateIndex("ix", "t", Json, "a", default(IndexTerm)));
        Assert.Contains("Term 2", missing.Message);
        Assert.Contains("'ix'", missing.Message);
        // ORML-412 S4 (701.1): Collate refuses a Number order at the call now, so the term is built by a
        // with-expression to keep the builder's own refusal (position, index name, inner exception) under test.
        var unbuildable = IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Number) with { Collation = "C" };
        var bad = Assert.Throws<ArgumentException>(() => builder.CreateIndex("ix", "t", Json, unbuildable));
        Assert.Contains("Term 1", bad.Message);
        Assert.Contains("'ix'", bad.Message);
        Assert.IsType<ArgumentException>(bad.InnerException);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "AC3 the method is part of the node's identity, a derived inverse is a DropIndex and the class is Reversible")]
    public void Ops()
    {
        var node = Assert.Single(new MigrationBuilder(PostgresProvider.Instance).CreateIndex("ix", "t", Json, "doc").Nodes);
        var other = Assert.Single(new MigrationBuilder(PostgresProvider.Instance).CreateIndex("ix", "t", Trigram, "doc").Nodes);
        var plain = Assert.Single(new MigrationBuilder(PostgresProvider.Instance).CreateIndex("ix", "t", IndexMethod.BTree, "doc").Nodes);
        var term = Assert.Single(new MigrationBuilder(PostgresProvider.Instance).CreateIndex("ix", "t", IndexTerm.JsonKeyOf("doc", "k")).Nodes);

        Assert.NotEqual(node, other);
        Assert.NotEqual(node, plain);
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(node));
        Assert.Equal(new DropIndex("ix"), MigrationOps.Inverse(node));
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(term));
        Assert.Equal(new DropIndex("ix"), MigrationOps.Inverse(term));
    }
}
