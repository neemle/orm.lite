using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-412 S9 on the Unit tier (no engine runs): an index has at least one term. The eight released array overloads keep
// their signature (a compiled caller must not break), so a call with no term is refused at run time, by the name of the
// index and of the argument; the node refuses the same shape again, before any statement, for a node built by hand or by a
// managed entity descriptor. The overload that takes a method takes a first term and does not compile without one
// (RoundTwoOverloadShapeTests).
public sealed class IndexNeedsATermTests
{
    private static readonly IndexMethod Json = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment);

    private static readonly IndexCondition[] Filter = [IndexCondition.Null("d")];

    private sealed record Overload(
        string Name, string Parameter, Func<MigrationBuilder, MigrationBuilder> Empty, Func<MigrationBuilder, MigrationBuilder> Null);

    // The eight released overloads: columns and terms, plain and unique, with and without a filter.
    private static readonly Overload[] Overloads =
    [
        new("CreateIndex(string[])", "columns",
            b => b.CreateIndex("ix", "t", new string[0]), b => b.CreateIndex("ix", "t", (string[])null!)),
        new("CreateUniqueIndex(string[])", "columns",
            b => b.CreateUniqueIndex("ix", "t", new string[0]), b => b.CreateUniqueIndex("ix", "t", (string[])null!)),
        new("CreateIndex(IndexTerm[])", "terms",
            b => b.CreateIndex("ix", "t", new IndexTerm[0]), b => b.CreateIndex("ix", "t", (IndexTerm[])null!)),
        new("CreateUniqueIndex(IndexTerm[])", "terms",
            b => b.CreateUniqueIndex("ix", "t", new IndexTerm[0]), b => b.CreateUniqueIndex("ix", "t", (IndexTerm[])null!)),
        new("CreateIndex(string[], filter)", "columns",
            b => b.CreateIndex("ix", "t", new string[0], Filter), b => b.CreateIndex("ix", "t", (string[])null!, Filter)),
        new("CreateUniqueIndex(string[], filter)", "columns",
            b => b.CreateUniqueIndex("ix", "t", new string[0], Filter), b => b.CreateUniqueIndex("ix", "t", (string[])null!, Filter)),
        new("CreateIndex(IndexTerm[], filter)", "terms",
            b => b.CreateIndex("ix", "t", new IndexTerm[0], Filter), b => b.CreateIndex("ix", "t", (IndexTerm[])null!, Filter)),
        new("CreateUniqueIndex(IndexTerm[], filter)", "terms",
            b => b.CreateUniqueIndex("ix", "t", new IndexTerm[0], Filter), b => b.CreateUniqueIndex("ix", "t", (IndexTerm[])null!, Filter)),
    ];

    public static TheoryData<int> Each()
    {
        var each = new TheoryData<int>();
        for (var i = 0; i < Overloads.Length; i++) each.Add(i);
        return each;
    }

    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    [Theory(DisplayName = "S9 AC1 each of the eight array overloads refuses an empty array by the index name and the argument name")]
    [MemberData(nameof(Each))]
    public void An_empty_array_is_refused(int overload)
    {
        var builder = Builder();
        var shape = Overloads[overload];

        var refusal = Assert.Throws<ArgumentException>(() => shape.Empty(builder));

        Assert.IsNotType<ArgumentNullException>(refusal);
        Assert.Equal(shape.Parameter, refusal.ParamName);
        Assert.Contains("The index 'ix' needs at least one term.", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(builder.Nodes);
    }

    [Theory(DisplayName = "S9 AC1 each of the eight array overloads refuses a null array with the argument name "
        + "(the four without a filter named a LINQ source before)")]
    [MemberData(nameof(Each))]
    public void A_null_array_is_refused(int overload)
    {
        var builder = Builder();
        var shape = Overloads[overload];

        var refusal = Assert.Throws<ArgumentNullException>(() => shape.Null(builder));

        Assert.Equal(shape.Parameter, refusal.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "S9 AC1 the method overload names the index and the argument "
        + "for a default first term and a default rest term")]
    public void A_default_term_is_refused_by_position()
    {
        var builder = Builder();

        var first = Assert.Throws<ArgumentException>(() => builder.CreateIndex("ix", "t", Json, default(IndexTerm)));
        var rest = Assert.Throws<ArgumentException>(
            () => builder.CreateIndex("ix", "t", Json, "a", default(IndexTerm)));

        Assert.Equal("first", first.ParamName);
        Assert.Contains("Term 1 of the index 'ix'", first.Message, StringComparison.Ordinal);
        Assert.Equal("rest", rest.ParamName);
        Assert.Contains("Term 2 of the index 'ix'", rest.Message, StringComparison.Ordinal);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "S9 AC1 working shapes are unchanged: one column, one term, columns beside a filter")]
    public void Working_shapes_build()
    {
        var builder = Builder()
            .CreateIndex("a", "t", "c")
            .CreateUniqueIndex("b", "t", IndexTerm.Asc("c"))
            .CreateIndex("c", "t", ["c"], Filter)
            .CreateIndex("d", "t", Json, IndexTerm.Asc("doc"))
            .CreateIndex("e", "t", IndexMethod.BTree, "c", "d");

        Assert.Equal(5, builder.Nodes.Count);
        Assert.All(builder.Nodes.Cast<CreateIndex>(), index => Assert.NotEmpty(index.Terms));
    }

    private static CreateIndex Empty(bool unique = false, IndexMethod method = default) =>
        new("ix", "t", NodeList.Empty, unique) { Method = method };

    public static TheoryData<string> Providers => new() { "postgres", "sqlite" };

    private static ISqlProvider Provider(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    [Theory(DisplayName = "S9 AC2 a node with no term is refused by Compile and by Validate, naming the index and the table")]
    [MemberData(nameof(Providers))]
    public void The_node_refuses_an_empty_index(string id)
    {
        var provider = Provider(id);

        foreach (var action in new Action[]
        {
            () => DdlCompiler.Compile(Empty(), provider),
            () => DdlCompiler.Validate(Empty(), provider),
            () => DdlCompiler.Compile(new ReconcileIndex(Empty(), NodeList.Empty), provider),
        })
        {
            var refusal = Assert.Throws<ArgumentException>(action);
            Assert.Contains("'ix'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("'t'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("has no term", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "S9 AC2 an index that is empty, unique and inverted reports the empty reason first")]
    public void The_empty_reason_comes_first()
    {
        var refusal = Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(Empty(true, Json), PostgresProvider.Instance));

        Assert.Contains("has no term", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("unique", refusal.Message, StringComparison.Ordinal);
    }

    private sealed class CountingSource(UnitLog log) : DbDataSource
    {
        public int Opened { get; private set; }

        public override string ConnectionString => "unit://empty-index";

        protected override DbConnection CreateDbConnection()
        {
            Opened++;
            return new UnitConnection(log);
        }
    }

    private sealed class DriverlessSqlite : ISqlProvider
    {
        private readonly ISqlProvider _inner = SqliteProvider.Instance;

        public string Id => _inner.Id;

        public CapabilitySet Capabilities => _inner.Capabilities;

        public IMigrationPlanner? Planner => _inner.Planner;

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    private static Node Table => new CreateTable("made", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)]);

    [Theory(DisplayName = "S9 AC2 a list with a table and an empty index is refused by ApplyAsync with no connection opened and no command run")]
    [MemberData(nameof(Providers))]
    public async Task Apply_runs_nothing(string id)
    {
        var log = new UnitLog();
        var source = new CountingSource(log);

        var refusal = await Assert.ThrowsAsync<ArgumentException>(() =>
            MigrationRunner.ApplyAsync(source, Provider(id), [Table, Empty()]));

        Assert.Contains("has no term", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.Opened);
        Assert.Empty(log.Lines);
    }

    [Fact(DisplayName = "S9 AC2 a version with a table and an empty index is refused by RunAsync before any statement of the version")]
    public async Task Run_runs_no_statement_of_the_version()
    {
        var log = new UnitLog();
        var source = new CountingSource(log);
        var version = MigrationContribution.Of("0100_empty", Reversibility.Irreversible, [Table, Empty()]);

        var refusal = await Assert.ThrowsAsync<ArgumentException>(() =>
            MigrationRunner.RunAsync(source, new DriverlessSqlite(), [version]));

        Assert.Contains("has no term", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(log.Commands, c => c.Text.Contains("\"made\"", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "S9 AC2 a managed entity with a zero-column index makes the empty node, which the compiler refuses; an unmanaged one still declares and makes none")]
    public void A_descriptor_with_no_column_is_safe_for_the_released_caller()
    {
        var managed = EntityDescriptor.Of("Managed", "managed_t", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Index("ix_none", false, false, new string[0]);
        var unmanaged = EntityDescriptor.Of("Unmanaged", "unmanaged_t", false)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Index("ix_none", false, false, new string[0]);

        var made = Assert.IsType<CreateIndex>(Assert.Single(OrmSchema.Of("t", managed).Indexes()));
        Assert.Empty(made.Terms);
        Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(made, PostgresProvider.Instance));
        Assert.Single(unmanaged.Indexes);
        Assert.Empty(OrmSchema.Of("t", unmanaged).Indexes());
    }
}
