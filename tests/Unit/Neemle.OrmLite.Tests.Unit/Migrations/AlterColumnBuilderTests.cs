using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-282 on the Unit tier: what the builder records, which changes the rules accept, and the statement PostgreSQL
// gets for them, with no engine. The same changes run on real SQLite and PostgreSQL in the Integration tier.
public sealed class AlterColumnBuilderTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    private static AlterColumn Only(MigrationBuilder builder) => Assert.IsType<AlterColumn>(Assert.Single(builder.Nodes));

    [Fact(DisplayName = "one call is one node: every facet and the combination are recorded, and equal calls give equal nodes")]
    public void One_node_per_call()
    {
        var combined = Only(Builder().AlterColumn("t", "c", c => c
            .ChangeType(ColumnType.Int32, ColumnType.Int64).SetDefault(0).SetNotNull()));

        Assert.Equal(
            new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64), new IntLit(0), false, false),
            combined);
        Assert.Equal(combined, Only(Builder().AlterColumn("t", "c", c => c
            .SetNotNull().SetDefault(0).ChangeType(new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64)))));
        Assert.Equal(new AlterColumn("t", "c", Nullable: true), Only(Builder().AlterColumn("t", "c", c => c.DropNotNull())));
        Assert.Equal(new AlterColumn("t", "c", DropDefault: true), Only(Builder().AlterColumn("t", "c", c => c.DropDefault())));
        Assert.Equal(
            new AlterColumn("t", "c", new TypeRef(ColumnType.Decimal, 10, 2), new TypeRef(ColumnType.Decimal, 12, 2)),
            Only(Builder().AlterColumn("t", "c", c => c.ChangeType(new TypeRef(ColumnType.Decimal, 10, 2), new TypeRef(ColumnType.Decimal, 12, 2)))));
    }

    [Theory(DisplayName = "a typed value or a Defaults node sets the default")]
    [InlineData("x", typeof(StringLit))]
    [InlineData(5, typeof(IntLit))]
    [InlineData(true, typeof(BoolLit))]
    [InlineData(1.5, typeof(BareLit))]
    public void Defaults_are_typed_literals(object value, Type node)
    {
        Assert.IsType(node, Only(Builder().AlterColumn("t", "c", c => c.SetDefault(value))).Default);
        Assert.IsType<ClockNow>(Only(Builder().AlterColumn("t", "c", c => c.SetDefault(Defaults.Now))).Default);
        Assert.IsType<Cast>(Only(Builder().AlterColumn("t", "c", c => c.SetDefault(Defaults.EmptyDocument))).Default);
        Assert.IsType<StringLit>(Only(Builder().AlterColumn("t", "c", c => c.SetDefault(Defaults.Text("y")))).Default);
    }

    [Fact(DisplayName = "an empty call, a facet stated twice, equal types and a null are refused at the call and add nothing")]
    public void Call_time_refusals()
    {
        var builder = Builder();

        Assert.Equal("change", Assert.Throws<ArgumentException>(() => builder.AlterColumn("t", "c", _ => { })).ParamName);
        Assert.Equal("to", Assert.Throws<ArgumentException>(() => builder.AlterColumn("t", "c", c => c.ChangeType(ColumnType.Text, ColumnType.Text))).ParamName);
        Assert.Throws<ArgumentNullException>(() => builder.AlterColumn("t", "c", null!));
        Assert.Throws<ArgumentNullException>(() => builder.AlterColumn(null!, "c", c => c.SetNotNull()));
        Assert.Throws<ArgumentNullException>(() => builder.AlterColumn("t", null!, c => c.SetNotNull()));
        Assert.Throws<ArgumentNullException>(() => builder.AlterColumn("t", "c", c => c.ChangeType(null!, new TypeRef(ColumnType.Text))));
        Assert.Throws<ArgumentNullException>(() => builder.AlterColumn("t", "c", c => c.ChangeType(new TypeRef(ColumnType.Text), null!)));
        Assert.Throws<ArgumentNullException>(() => builder.AlterColumn("t", "c", c => c.SetDefault((Node)null!)));
        Assert.Throws<ArgumentNullException>(() => builder.AlterColumn("t", "c", c => c.SetDefault((object)null!)));
        Assert.Contains("type", Assert.Throws<InvalidOperationException>(() => builder.AlterColumn("t", "c", c => c
            .ChangeType(ColumnType.Int32, ColumnType.Int64).ChangeType(ColumnType.Int32, ColumnType.Text))).Message, StringComparison.Ordinal);
        Assert.Contains("default", Assert.Throws<InvalidOperationException>(() => builder.AlterColumn("t", "c", c => c.SetDefault(1).SetDefault(2))).Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => builder.AlterColumn("t", "c", c => c.SetDefault(1).DropDefault()));
        Assert.Throws<InvalidOperationException>(() => builder.AlterColumn("t", "c", c => c.DropDefault().SetDefault(1)));
        Assert.Throws<InvalidOperationException>(() => builder.AlterColumn("t", "c", c => c.SetNotNull().DropNotNull()));
        Assert.Throws<InvalidOperationException>(() => builder.AlterColumn("t", "c", c => c.SetNotNull().SetNotNull()));

        Assert.Empty(builder.Nodes);
    }

    [Theory(DisplayName = "a default node that is not a typed literal or a Defaults node is refused by name, so no text of the caller enters")]
    [InlineData(typeof(RawSql))]
    [InlineData(typeof(BareLit))]
    [InlineData(typeof(ColumnRef))]
    [InlineData(typeof(NullLit))]
    public void Foreign_default_nodes_are_refused(Type kind)
    {
        Node node = kind == typeof(RawSql) ? new RawSql(null, "1; x") : kind == typeof(BareLit) ? new BareLit("1; x") : kind == typeof(ColumnRef) ? new ColumnRef("a") : new NullLit();
        var builder = Builder();

        var refusal = Assert.Throws<ArgumentException>(() => builder.AlterColumn("t", "c", c => c.SetDefault(node)));

        Assert.Contains(node.Name, refusal.Message, StringComparison.Ordinal);
        Assert.Empty(builder.Nodes);
        var hand = new AlterColumn("t", "c", Default: node);
        Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(hand, PostgresProvider.Instance));
    }

    [Fact(DisplayName = "the builder refuses a bare numeric literal as a default, while validation accepts the same node built by hand, as what a typed number writes")]
    public void Bare_number_is_refused_by_the_builder_only()
    {
        var node = new BareLit("1");
        var builder = Builder();

        Assert.Throws<ArgumentException>(() => builder.AlterColumn("t", "c", c => c.SetDefault(node)));

        Assert.Empty(builder.Nodes);
        var hand = new AlterColumn("t", "c", Default: node);
        DdlCompiler.Validate(hand, PostgresProvider.Instance);
        DdlCompiler.Validate(hand, SqliteProvider.Instance);
    }

    [Fact(DisplayName = "no public member of the new surface takes statement text: the only string parameters are the table and the column")]
    public void No_member_takes_text()
    {
        var methods = typeof(ColumnAlteration).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        Assert.NotEmpty(methods);
        Assert.DoesNotContain(methods, m => m.GetParameters().Any(p => p.ParameterType == typeof(string)));
        var alter = typeof(MigrationBuilder).GetMethod(nameof(MigrationBuilder.AlterColumn))!;
        Assert.Equal(["table", "column", "change"], alter.GetParameters().Select(p => p.Name));
    }

    // ---- the rules: the accepted set is exactly the table, on both providers, before any statement

    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    private static TypeRef Of(ColumnType kind) => kind == ColumnType.Decimal ? new TypeRef(kind, 12, 2) : new TypeRef(kind);

    private static bool Accepted(ColumnType from, ColumnType to) =>
        (from, to) is (ColumnType.Int32, ColumnType.Int64 or ColumnType.Double or ColumnType.Decimal or ColumnType.Text)
            or (ColumnType.Int64, ColumnType.Decimal or ColumnType.Text)
            or (ColumnType.Uuid, ColumnType.Text);

    private static void Check(AlterColumn node, ISqlProvider provider)
    {
        DdlCompiler.Validate(node, provider);
        provider.Planner!.Validate([node]);
    }

    [Fact(DisplayName = "every type pair: the accepted set is exactly the table of conversions, on the renderer and both planners")]
    public void Every_pair_matrix()
    {
        var kinds = Enum.GetValues<ColumnType>();
        var accepted = 0;
        foreach (var provider in Providers)
            foreach (var from in kinds)
                foreach (var to in kinds)
                {
                    if (from == to && from != ColumnType.Decimal) continue;
                    var left = Of(from);
                    var right = from == to ? new TypeRef(ColumnType.Decimal, 14, 2) : Of(to);
                    var node = new AlterColumn("orders", "total", left, right);
                    var expected = from == to || Accepted(from, to);

                    if (expected)
                    {
                        Check(node, provider);
                        accepted++;
                        continue;
                    }
                    var refusal = Assert.Throws<NotSupportedException>(() => Check(node, provider));
                    Assert.Contains("orders", refusal.Message, StringComparison.Ordinal);
                    Assert.Contains("total", refusal.Message, StringComparison.Ordinal);
                    Assert.Contains(AlterColumnName(left), refusal.Message, StringComparison.Ordinal);
                    Assert.Contains(AlterColumnName(right), refusal.Message, StringComparison.Ordinal);
                }

        Assert.Equal(2 * (4 + 2 + 1 + 1), accepted);
    }

    private static string AlterColumnName(TypeRef type) =>
        type.Kind == ColumnType.Decimal ? $"Decimal({type.Precision}, {type.Scale})" : type.Kind.ToString();

    [Theory(DisplayName = "decimal shapes: a target that keeps every fractional digit is accepted, a scale reduction and an unbounded-to-bounded change are refused")]
    [InlineData(12, 2, 14, 2, true)]
    [InlineData(12, 2, 12, 4, true)]
    [InlineData(12, 2, 10, 2, true)]
    [InlineData(12, 2, 0, 0, true)]
    [InlineData(12, 2, 12, 1, false)]
    [InlineData(12, 2, 9, 0, false)]
    [InlineData(0, 0, 12, 2, false)]
    [InlineData(0, 0, 0, 0, false)]
    public void Decimal_shapes(int p, int s, int p2, int s2, bool accepted)
    {
        var node = new AlterColumn("t", "c", new TypeRef(ColumnType.Decimal, p, s), new TypeRef(ColumnType.Decimal, p2, s2));

        foreach (var provider in Providers)
        {
            if (accepted) Check(node, provider);
            else Assert.ThrowsAny<Exception>(() => Check(node, provider));
        }
        if (!accepted && (p, s) != (p2, s2)) Assert.Throws<NotSupportedException>(() => DdlCompiler.Validate(node, SqliteProvider.Instance));
    }

    [Theory(DisplayName = "an ill-formed decimal on either side is a shape refusal that names the column")]
    [InlineData(2, 5)]
    [InlineData(-1, 0)]
    [InlineData(5, -1)]
    [InlineData(0, 3)]
    public void Ill_formed_decimals(int p, int s)
    {
        var bad = new TypeRef(ColumnType.Decimal, p, s);

        var left = Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new AlterColumn("t", "c", bad, new TypeRef(ColumnType.Decimal, 12, 2)), PostgresProvider.Instance));
        var right = Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), bad), SqliteProvider.Instance));

        Assert.Contains("'c'", left.Message, StringComparison.Ordinal);
        Assert.Contains("'c'", right.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "SQLite refuses a decimal wider than 28 digits and PostgreSQL accepts it")]
    public void Wide_decimal()
    {
        var node = new AlterColumn("t", "c", new TypeRef(ColumnType.Int64), new TypeRef(ColumnType.Decimal, 30, 2));

        Check(node, PostgresProvider.Instance);
        Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([node]));
    }

    [Fact(DisplayName = "a node that asks for nothing, one side of a type change, both a default and its drop, or equal types is a shape refusal")]
    public void Shape_refusals()
    {
        var int32 = new TypeRef(ColumnType.Int32);
        var shapes = new AlterColumn[]
        {
            new("t", "c"),
            new("t", "c", From: int32),
            new("t", "c", To: int32),
            new("t", "c", Default: new IntLit(1), DropDefault: true),
            new("t", "c", int32, int32),
            new("", "c", Nullable: true),
            new("t", "", Nullable: true),
        };

        foreach (var shape in shapes)
            foreach (var provider in Providers)
            {
                Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(shape, provider));
                Assert.Throws<InvalidOperationException>(() => provider.Planner!.Validate([shape]));
            }
    }

    [Fact(DisplayName = "a refused change never reaches a recording connection: the unit is not begun and no command runs")]
    public async Task Refusal_runs_nothing()
    {
        var store = new Doubles.FakeDatabase();
        var refused = new AlterColumn("t", "c", new TypeRef(ColumnType.Int64), new TypeRef(ColumnType.Int32));

        await Assert.ThrowsAsync<NotSupportedException>(() => MigrationRunner.ApplyAsync(
            store.Source(), PostgresProvider.Instance, [refused]));
        await Assert.ThrowsAsync<NotSupportedException>(() => MigrationRunner.ApplyAsync(
            store.Source(), SqliteProvider.Instance, [refused]));

        Assert.Empty(store.Executed);
    }

    // ---- PostgreSQL text

    private static string Pg(AlterColumn node) => Assert.Single(DdlCompiler.Render([node], PostgresProvider.Instance));

    [Fact(DisplayName = "PostgreSQL: one statement per node, the clauses in the order type, default, nullability, with no conversion text")]
    public void Postgres_text()
    {
        Assert.Equal(
            "ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DATA TYPE bigint, ALTER COLUMN \"c\" SET DEFAULT 0, ALTER COLUMN \"c\" SET NOT NULL",
            Pg(new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64), new IntLit(0), false, false)));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DATA TYPE bigint",
            Pg(new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64))));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DATA TYPE numeric(12, 2)",
            Pg(new AlterColumn("t", "c", new TypeRef(ColumnType.Int64), new TypeRef(ColumnType.Decimal, 12, 2))));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DATA TYPE numeric",
            Pg(new AlterColumn("t", "c", new TypeRef(ColumnType.Int64), new TypeRef(ColumnType.Decimal))));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DATA TYPE double precision",
            Pg(new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Double))));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DATA TYPE text, ALTER COLUMN \"c\" DROP DEFAULT",
            Pg(new AlterColumn("t", "c", new TypeRef(ColumnType.Uuid), new TypeRef(ColumnType.Text), DropDefault: true)));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" DROP NOT NULL", Pg(new AlterColumn("t", "c", Nullable: true)));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET NOT NULL", Pg(new AlterColumn("t", "c", Nullable: false)));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" DROP DEFAULT, ALTER COLUMN \"c\" DROP NOT NULL",
            Pg(new AlterColumn("t", "c", DropDefault: true, Nullable: true)));
    }

    [Fact(DisplayName = "PostgreSQL: every typed default kind, Defaults.Now and the empty document are written by the existing writer, and quotes are doubled")]
    public void Postgres_defaults()
    {
        string Default(Node value) => Pg(new AlterColumn("t", "c", Default: value));

        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DEFAULT 'it''s'", Default(new StringLit("it's")));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DEFAULT -5", Default(new IntLit(-5)));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DEFAULT true", Default(new BoolLit(true)));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DEFAULT now()", Default(new ClockNow()));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DEFAULT 1.5", Default(new BareLit("1.5", true)));
        Assert.Contains("'{}'", Default(Defaults.EmptyDocument), StringComparison.Ordinal);
        Assert.Equal("ALTER TABLE \"we\"\"ird\" ALTER COLUMN \"c\"\"d\" DROP NOT NULL", Pg(new AlterColumn("we\"ird", "c\"d", Nullable: true)));
    }

    // ---- SQLite is planned, never rendered; a provider that holds None refuses before any statement

    [Fact(DisplayName = "SQLite: the node is planned against the live catalog and may rebuild, also inside a script; rendering it names the runner")]
    public void Sqlite_static()
    {
        var node = new AlterColumn("t", "c", Nullable: true);

        Assert.Equal(Disposition.Planned, SqliteDispositions.Of(node));
        Assert.True(SqliteDispositions.MayRebuild(node));
        Assert.True(SqliteDispositions.MayRebuild(new Script([node])));
        Assert.Contains("MigrationRunner", Assert.Throws<NotSupportedException>(
            () => DdlCompiler.Render([node], SqliteProvider.Instance)).Message, StringComparison.Ordinal);
        Assert.Contains("MigrationRunner", Assert.Throws<NotSupportedException>(
            () => SqliteProvider.Instance.CreateSerializer().Serialize(node)).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the node asks for its capability, and a decimal on either side asks for ExactDecimal through its type")]
    public void Requires_and_children()
    {
        var node = new AlterColumn("t", "c", new TypeRef(ColumnType.Decimal, 10, 2), new TypeRef(ColumnType.Decimal, 12, 2), new IntLit(0));

        Assert.Equal([Capability.AlterColumn], node.Requires());
        Assert.Equal([node.From!, node.To!, node.Default!], node.Children());
        Assert.Equal([Capability.ExactDecimal], node.From!.Requires());
        Assert.Empty(new AlterColumn("t", "c", Nullable: true).Children());
    }

    private sealed class WithoutAlterColumn : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => _inner.Id;

        public CapabilitySet Capabilities => _inner.Capabilities.With(Capability.AlterColumn, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Task StampActorAsync(System.Data.Common.DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            _inner.StampActorAsync(connection, actor, ct);
    }

    [Fact(DisplayName = "a provider that holds AlterColumn as None refuses by name before any statement")]
    public async Task None_refuses()
    {
        var store = new Doubles.FakeDatabase();
        var node = new AlterColumn("t", "c", Nullable: true);

        var refusal = Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Render([node], new WithoutAlterColumn()));
        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(
            store.Source(), new WithoutAlterColumn(), [node]));

        Assert.Contains("AlterColumn", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(store.Executed);
    }

    // ---- classification

    [Fact(DisplayName = "the operation is classified Unknown, has no inverse and no derived down, and a Reversible migration holding it is reported")]
    public void Classification()
    {
        var node = new AlterColumn("t", "c", Nullable: true);

        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(node));
        Assert.Null(MigrationOps.Inverse(node));
        Assert.Null(MigrationOps.DeriveDown([new CreateIndex("i", "t", [new ColumnRef("c")]), node]));
        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, MigrationOps.Audit([node], Reversibility.Reversible, false));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit([node], Reversibility.Reversible, true));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit([node], Reversibility.Irreversible, false));
    }
}
