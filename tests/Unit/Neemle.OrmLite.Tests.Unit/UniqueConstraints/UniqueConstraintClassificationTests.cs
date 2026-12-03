using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.UniqueConstraints;

using UnitLog = Neemle.OrmLite.Tests.Unit.Migrations.UnitLog;
using UnitSource = Neemle.OrmLite.Tests.Unit.Migrations.UnitSource;

// ORML-286 on the Unit tier: how the new operations are classified and inverted (CX5), that a library-owned table is refused
// by name for the add, that a guarded or kind-checked operation cannot be nested in a script, the capability refusals before
// any command, and the completeness of the new nodes and members.
public sealed class UniqueConstraintClassificationTests
{
    private static AddConstraint Add(bool guarded = false, string table = "t") =>
        new(table, new UniqueDef("uq", [new ColumnRef("b"), new ColumnRef("a")])) { IfNotExists = guarded };

    [Fact(DisplayName = "the plain add is Reversible with the kind-checked inverse DropConstraint { OnlyKind = Unique }, and the guarded add is Unknown with no inverse")]
    public void Classification_and_inverse()
    {
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(Add()));
        Assert.Equal(new DropConstraint("t", "uq") { OnlyKind = CatalogConstraintKind.Unique }, MigrationOps.Inverse(Add()));
        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(Add(guarded: true)));
        Assert.Null(MigrationOps.Inverse(Add(guarded: true)));
        Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(new DropConstraint("t", "uq") { OnlyKind = CatalogConstraintKind.Unique }));
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32))], [new UniqueDef("uq", [new ColumnRef("a")])])));
    }

    [Fact(DisplayName = "the derived Down of a migration reverses the adds in order, and a migration that holds a guarded add has no derived Down")]
    public void Derived_down()
    {
        var table = new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32))]);

        var down = MigrationOps.DeriveDown([table, Add()]);

        Assert.Equal<Node>([new DropConstraint("t", "uq") { OnlyKind = CatalogConstraintKind.Unique }, new DropTable("t")], down!);
        Assert.Null(MigrationOps.DeriveDown([table, Add(guarded: true)]));
        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, MigrationOps.Audit([Add(guarded: true)], Reversibility.Reversible, false));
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

    [Theory(DisplayName = "adding a constraint to a table the library keeps for itself is refused by name before any statement, plain, guarded and inside a script, naming AddConstraint")]
    [MemberData(nameof(OwnedTables))]
    public async Task Owned_tables_are_refused(string provider, string table)
    {
        foreach (var node in new Node[] { Add(table: table), Add(true, table), new Script([Add(table: table)]) })
        {
            var refusal = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(node, Provider(provider)));
            Assert.Equal(table, refusal.Name);
            Assert.Equal(provider, refusal.Provider);
            Assert.Contains("cannot change its constraints with AddConstraint;", refusal.Message, StringComparison.Ordinal);

            var log = new UnitLog();
            await using var source = new UnitSource(log);
            await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(source, Provider(provider), [node]));
            Assert.Empty(log.Lines);
        }
    }

    [Fact(DisplayName = "the drop refusal for an owned table keeps its words, and a table that only resembles an owned name is not owned (PostgreSQL compares exactly, SQLite folds ASCII case)")]
    public void Owned_names_and_the_drop_message()
    {
        var drop = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(new DropConstraint(MigrationRunner.HistoryTable, "x", true), PostgresProvider.Instance));

        Assert.Equal(
            $"the table '{MigrationRunner.HistoryTable}' belongs to the library on provider 'postgres', so a migration cannot change its constraints with DropConstraint; nothing was executed.",
            drop.Message);
        DdlCompiler.Validate(Add(table: "SCHEMA_MIGRATIONS"), PostgresProvider.Instance);
        DdlCompiler.Validate(Add(table: "orders"), PostgresProvider.Instance);
        DdlCompiler.Validate(Add(table: "orders"), SqliteProvider.Instance);
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(Add(table: "SCHEMA_MIGRATIONS"), SqliteProvider.Instance));
    }

    [Fact(DisplayName = "a guarded add and a kind-checked drop inside a Script are refused by name on both providers, with the plain forms planned as before")]
    public void Script_nesting()
    {
        var kind = new DropConstraint("t", "uq") { OnlyKind = CatalogConstraintKind.Unique };

        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var guarded = Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new Script([Add(guarded: true)]), provider));
            var drop = Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new Script([new DropTable("x"), kind]), provider));

            Assert.Contains("AddConstraint cannot be a member of a Script", guarded.Message, StringComparison.Ordinal);
            Assert.Contains("DropConstraint cannot be a member of a Script", drop.Message, StringComparison.Ordinal);
            Assert.Contains("decided against the live catalogue", drop.Message, StringComparison.Ordinal);
            DdlCompiler.Validate(new Script([Add(), new DropConstraint("t", "uq")]), provider);
        }
        Assert.NotNull(PostgresProvider.Instance.Planner);
        Assert.Throws<InvalidOperationException>(() => PostgresProvider.Instance.Planner!.Validate([new Script([kind])]));
        Assert.Throws<InvalidOperationException>(() => SqliteProvider.Instance.Planner.Validate([new Script([Add(guarded: true)])]));
    }

    // PostgreSQL as it renders, with one capability taken away and no planner of its own, so the runner's default runs.
    private sealed class WithoutProvider(Capability missing) : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => "bare";

        public CapabilitySet Capabilities => _inner.Capabilities.With(missing, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    [Theory(DisplayName = "a provider without AlterConstraint refuses the add, guarded or not, and one without CatalogGuard refuses the guarded add, by name, and applying issues no command")]
    [InlineData(Capability.AlterConstraint, false)]
    [InlineData(Capability.AlterConstraint, true)]
    [InlineData(Capability.CatalogGuard, true)]
    public async Task Refused_before_any_command(Capability missing, bool guarded)
    {
        var provider = new WithoutProvider(missing);
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var node = Add(guarded);

        var validate = Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Validate(node, provider));
        var apply = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(source, provider, [node]));

        Assert.Equal(missing, validate.Capability);
        Assert.Equal(missing, apply.Capability);
        Assert.Equal("AddConstraint", apply.Node);
        Assert.Empty(log.Lines);
        DdlCompiler.Validate(Add(), new WithoutProvider(Capability.CatalogGuard));
    }

    [Fact(DisplayName = "the new nodes list their children, accept the visitor and ask for the capabilities the add needs")]
    public void Node_completeness()
    {
        var unique = new UniqueDef("uq", [new ColumnRef("a"), new ColumnRef("b")]);
        var add = new AddConstraint("t", unique);

        Assert.Equal<Node>([new ColumnRef("a"), new ColumnRef("b")], unique.Children());
        Assert.Equal<Node>([unique], add.Children());
        Assert.Equal(CatalogConstraintKind.Unique, unique.Kind);
        Assert.Equal("uq", ((TableConstraintDef)unique).Constraint);
        Assert.Equal([Capability.AlterConstraint], add.Requires());
        Assert.Equal([Capability.AlterConstraint, Capability.CatalogGuard], (add with { IfNotExists = true }).Requires());
        Assert.Null(new DropConstraint("t", "c").OnlyKind);
        Assert.Equal([Capability.AlterConstraint], new DropConstraint("t", "c") { OnlyKind = CatalogConstraintKind.Check }.Requires());
    }

    [Fact(DisplayName = "no parameter of a new public member can take a Node or statement text: every one is a string, a string list, a bool or the table builder, and no member is named for a provider")]
    public void No_member_takes_text_or_a_node()
    {
        var members = new[]
        {
            typeof(TableConstraints).GetMethod(nameof(TableConstraints.PrimaryKey))!,
            typeof(TableConstraints).GetMethod(nameof(TableConstraints.Unique))!,
        }.Concat(typeof(MigrationBuilder).GetMethods().Where(m => m.Name == nameof(MigrationBuilder.AddUniqueConstraint))).ToList();

        Assert.Equal(4, members.Count);
        foreach (var member in members)
            foreach (var parameter in member.GetParameters())
            {
                var type = parameter.ParameterType;
                Assert.False(typeof(Node).IsAssignableFrom(type), member.Name + "." + parameter.Name);
                Assert.True(
                    type == typeof(string) || type == typeof(string[]) || type == typeof(IReadOnlyList<string>) || type == typeof(bool) || type == typeof(TableBuilder),
                    member.Name + "." + parameter.Name + " is " + type);
            }
        Assert.Equal(["table", "name", "columns", "ifNotExists"], typeof(MigrationBuilder).GetMethods()
            .First(m => m.Name == nameof(MigrationBuilder.AddUniqueConstraint) && m.GetParameters()[2].ParameterType == typeof(IReadOnlyList<string>))
            .GetParameters().Select(p => p.Name));
    }
}
