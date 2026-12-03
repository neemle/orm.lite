using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.CheckConstraints;

using UnitLog = Neemle.OrmLite.Tests.Unit.Migrations.UnitLog;
using UnitSource = Neemle.OrmLite.Tests.Unit.Migrations.UnitSource;

// ORML-281 on the Unit tier: how the CHECK operations are classified and inverted (CX5), that a library-owned table is refused by
// name for the add and for every drop form, that a guarded or check-only operation cannot be nested in a script, the capability
// refusals before any command, and the completeness of the new nodes.
public sealed class CheckConstraintClassificationTests
{
    private static Node Positive() => new Compare(CompareOp.Greater, new ColumnRef("a"), new IntLit(0));

    private static AddConstraint Add(bool guarded = false, string table = "t") =>
        new(table, new CheckDef("ck", Positive())) { IfNotExists = guarded };

    private static DropConstraint DropCheck(string table = "t", bool ifExists = false) =>
        new(table, "ck", ifExists) { OnlyKind = CatalogConstraintKind.Check };

    [Fact(DisplayName = "the plain add is Reversible with the kind-checked inverse DropConstraint { OnlyKind = Check }, the guarded add is Unknown with no inverse, and every drop is Lossy")]
    public void Classification_and_inverse()
    {
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(Add()));
        Assert.Equal(new DropConstraint("t", "ck") { OnlyKind = CatalogConstraintKind.Check }, MigrationOps.Inverse(Add()));
        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(Add(guarded: true)));
        Assert.Null(MigrationOps.Inverse(Add(guarded: true)));
        Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(DropCheck()));
        Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(DropCheck(ifExists: true)));
        Assert.Null(MigrationOps.Inverse(DropCheck()));
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32))], [new CheckDef("ck", Positive())])));
    }

    [Fact(DisplayName = "the derived Down of a migration reverses the adds in order, a migration that holds a guarded add has no derived Down, and one that holds a drop has none")]
    public void Derived_down()
    {
        var table = new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32))]);

        var down = MigrationOps.DeriveDown([table, Add()]);

        Assert.Equal<Node>([new DropConstraint("t", "ck") { OnlyKind = CatalogConstraintKind.Check }, new DropTable("t")], down!);
        Assert.Null(MigrationOps.DeriveDown([table, Add(guarded: true)]));
        Assert.Null(MigrationOps.DeriveDown([DropCheck()]));
        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, MigrationOps.Audit([Add(guarded: true)], Reversibility.Reversible, false));
        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, MigrationOps.Audit([DropCheck()], Reversibility.Reversible, false));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit([Add()], Reversibility.Reversible, false));
        Assert.Equal(ReversibilityFinding.DeclaredIrreversibleButInvertible, MigrationOps.Audit([Add()], Reversibility.Irreversible, false));
    }

    public static TheoryData<string, string> OwnedTables() => new()
    {
        { "postgres", MigrationRunner.HistoryTable },
        { "postgres", RowHistoryDdl.TableName },
        { "sqlite", MigrationRunner.HistoryTable },
        { "sqlite", RowHistoryDdl.TableName },
        { "sqlite", "orm_object_markers" },
        { "sqlite", "ORM_OBJECT_MARKERS" },
    };

    private static ISqlProvider Provider(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    [Theory(DisplayName = "adding a check to, or dropping one from, a table the library keeps for itself is refused by name before any statement, in every form and inside a script, naming the member")]
    [MemberData(nameof(OwnedTables))]
    public async Task Owned_tables_are_refused(string provider, string table)
    {
        var nodes = new (Node Node, string Member)[]
        {
            (Add(table: table), "AddConstraint"),
            (Add(true, table), "AddConstraint"),
            (new Script([Add(table: table)]), "AddConstraint"),
            (DropCheck(table), "DropConstraint"),
            (DropCheck(table, true), "DropConstraint"),
        };
        foreach (var (node, member) in nodes)
        {
            var refusal = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(node, Provider(provider)));
            Assert.Equal(table, refusal.Name);
            Assert.Equal(provider, refusal.Provider);
            Assert.Contains("cannot change its constraints with " + member + ";", refusal.Message, StringComparison.Ordinal);

            var log = new UnitLog();
            await using var source = new UnitSource(log);
            await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(source, Provider(provider), [node]));
            Assert.Empty(log.Lines);
        }
    }

    [Fact(DisplayName = "a table that only resembles an owned name is not owned: PostgreSQL compares exactly and SQLite folds ASCII case")]
    public void Owned_names_resemblance()
    {
        DdlCompiler.Validate(Add(table: "SCHEMA_MIGRATIONS"), PostgresProvider.Instance);
        DdlCompiler.Validate(DropCheck("SCHEMA_MIGRATIONS"), PostgresProvider.Instance);
        DdlCompiler.Validate(Add(table: "orders"), PostgresProvider.Instance);
        DdlCompiler.Validate(Add(table: "orders"), SqliteProvider.Instance);
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(Add(table: "SCHEMA_MIGRATIONS"), SqliteProvider.Instance));
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(DropCheck("SCHEMA_MIGRATIONS"), SqliteProvider.Instance));
    }

    [Fact(DisplayName = "a CreateTable that carries a check is not an owned-table refusal, and a column check on the library's own table name in a CreateTable is the author's")]
    public void Create_table_is_not_owned_checked()
    {
        var node = new CreateTable("orders", [new ColumnDef("a", new TypeRef(ColumnType.Int32)) { Check = new CheckDef("ck", Positive()) }]);

        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
            DdlCompiler.Validate(node, provider);
    }

    [Fact(DisplayName = "a guarded add and a check-only drop inside a Script are refused by name on both providers, with the plain forms planned as before")]
    public void Script_nesting()
    {
        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var guarded = Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new Script([Add(guarded: true)]), provider));
            var drop = Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new Script([new DropTable("x"), DropCheck()]), provider));

            Assert.Contains("AddConstraint cannot be a member of a Script", guarded.Message, StringComparison.Ordinal);
            Assert.Contains("DropConstraint cannot be a member of a Script", drop.Message, StringComparison.Ordinal);
            Assert.Contains("decided against the live catalogue", drop.Message, StringComparison.Ordinal);
            DdlCompiler.Validate(new Script([Add(), new DropConstraint("t", "ck")]), provider);
        }
        Assert.Throws<InvalidOperationException>(() => SqliteProvider.Instance.Planner.Validate([new Script([DropCheck()])]));
    }

    // PostgreSQL as it renders, with one capability taken away and no planner of its own, so the runner's default runs.
    private sealed class WithoutCapability(Capability missing) : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => "bare";

        public CapabilitySet Capabilities => _inner.Capabilities.With(missing, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    [Theory(DisplayName = "a provider without AlterConstraint refuses the add and the drop, a provider without CatalogGuard refuses the guarded add, and one without ExactDecimal or JsonDocument refuses a predicate term that needs it, by name, with no command issued")]
    [InlineData(Capability.AlterConstraint, 0)]
    [InlineData(Capability.AlterConstraint, 1)]
    [InlineData(Capability.CatalogGuard, 1)]
    [InlineData(Capability.AlterConstraint, 2)]
    [InlineData(Capability.ExactDecimal, 3)]
    [InlineData(Capability.JsonDocument, 4)]
    public async Task Refused_before_any_command(Capability missing, int shape)
    {
        var provider = new WithoutCapability(missing);
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        Node node = shape switch
        {
            0 => Add(),
            1 => Add(true),
            2 => DropCheck(),
            3 => new AddConstraint("t", new CheckDef("ck", ColumnPredicate.Greater(ColumnValue.Column("a"), ColumnValue.Decimal(1m)).ToNode())),
            _ => new AddConstraint("t", new CheckDef("ck", ColumnPredicate.IsNotNull(ColumnValue.JsonKeyValue("doc", new JsonKey("k"))).ToNode())),
        };

        var validate = Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Validate(node, provider));
        var apply = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(source, provider, [node]));

        Assert.Equal(missing, validate.Capability);
        Assert.Equal(missing, apply.Capability);
        Assert.Empty(log.Lines);
        DdlCompiler.Validate(Add(), new WithoutCapability(Capability.CatalogGuard));
    }

    [Fact(DisplayName = "the new node lists its children, accepts the visitor and the column lists its check as a child")]
    public void Node_completeness()
    {
        var check = new CheckDef("ck", Positive());
        var add = new AddConstraint("t", check);
        var column = new ColumnDef("a", new TypeRef(ColumnType.Int32), true, false, new IntLit(1)) { Check = check };

        Assert.Equal<Node>([Positive()], check.Children());
        Assert.Equal<Node>([check], add.Children());
        Assert.Equal(CatalogConstraintKind.Check, check.Kind);
        Assert.Equal("ck", ((TableConstraintDef)check).Constraint);
        Assert.Equal([Capability.AlterConstraint], add.Requires());
        Assert.Equal<Node>([new TypeRef(ColumnType.Int32), new IntLit(1), check], column.Children());
        Assert.Equal<Node>([new TypeRef(ColumnType.Int32)], new ColumnDef("a", new TypeRef(ColumnType.Int32)).Children());
        Assert.Equal(check, column.Check);
    }
}
