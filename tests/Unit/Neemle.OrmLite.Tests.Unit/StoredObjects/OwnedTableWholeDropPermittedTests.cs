using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-434, design D6, OWNER-DECISION 0c85d6a9 on ORML-434 and 68547d4d on ORML-403 (owner decision B2): DropTable,
// DropColumn, RenameTable and AlterColumn of the library's own tables (schema_migrations, row_history and, on SQLite,
// orm_object_markers) are PERMITTED. The user chooses the model of the migration table; the library has no setting for
// it, the docs state what follows (docs/migrations.md, "Changing the library's own tables") and the author carries the
// risk. The constraint operations stay refused, which is the boundary of the permission. A reversal of the decision
// must change this class first.
//
// What the engines do after such a change is pinned on real engines by OwnedTableWholeDropSqliteTests and
// OwnedTableWholeDropPostgresTests; this class pins that the library accepts the operation, renders it and hands it
// to the driver, on the shipped providers and on a wrapper that reports one shipped id and forwards the other
// shipped serializer, and that the derived Down of such an operation is audited as not invertible.
public sealed class OwnedTableWholeDropPermittedTests
{
    private const string Postgres = "postgres";

    private const string Sqlite = "sqlite";

    private sealed class Wrapper(ISqlProvider inner, string id) : ISqlProvider
    {
        public string Id => id;

        public CapabilitySet Capabilities => inner.Capabilities;

        public ISerializer CreateSerializer() => inner.CreateSerializer();

        public Node Lower(Node tree) => inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            Task.CompletedTask;
    }

    // The providers: the two shipped ones and the two mixed wrappers (no planner, so the runner validates and renders
    // through the library's own statement planner and the statements reach the driver).
    private static ISqlProvider Provider(string name) => name switch
    {
        "postgres" => PostgresProvider.Instance,
        "sqlite" => SqliteProvider.Instance,
        "sqlite-over-postgres" => new Wrapper(PostgresProvider.Instance, Sqlite),
        "postgres-over-sqlite" => new Wrapper(SqliteProvider.Instance, Postgres),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such provider in this test."),
    };

    private static readonly string[] Common = ["schema_migrations", "row_history"];

    // The library tables of a provider, as the rule of that provider names them. SQLite compares ASCII case folded.
    public static TheoryData<string, string> Tables()
    {
        var data = new TheoryData<string, string>();
        foreach (var provider in new[] { "postgres", "sqlite", "sqlite-over-postgres", "postgres-over-sqlite" })
        {
            foreach (var table in Common) data.Add(provider, table);
            if (provider is "sqlite" or "postgres-over-sqlite")
            {
                data.Add(provider, "orm_object_markers");
                data.Add(provider, "ORM_OBJECT_MARKERS");
                data.Add(provider, "Row_History");
            }
        }

        return data;
    }

    private static Node[] Permitted(string table) =>
    [
        new DropTable(table),
        new RenameTable(table, table + "_old"),
        new DropColumn(table, "version"),
        new AlterColumn(table, "applied_at", Nullable: true),
    ];

    [Theory(DisplayName = "DropTable, RenameTable, DropColumn and AlterColumn of a library table are accepted by "
        + "validation on a shipped provider and on a mixed wrapper")]
    [MemberData(nameof(Tables))]
    public void Validate_accepts_the_four_operations(string provider, string table)
    {
        foreach (var operation in Permitted(table)) DdlCompiler.Validate(operation, Provider(provider));
    }

    [Theory(DisplayName = "DropTable and RenameTable of a library table are rendered, not refused")]
    [MemberData(nameof(Tables))]
    public void Compile_renders_the_table_operations(string provider, string table)
    {
        var dropped = DdlCompiler.Compile(new DropTable(table), Provider(provider)).Single();
        var renamed = DdlCompiler.Compile(new RenameTable(table, table + "_old"), Provider(provider)).Single();

        Assert.Contains("DROP TABLE", dropped.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RENAME", renamed.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory(DisplayName = "the runner hands the table operations on a library table to the driver on a plannerless "
        + "wrapper, as it does for any table")]
    [InlineData("sqlite-over-postgres", "schema_migrations")]
    [InlineData("sqlite-over-postgres", "row_history")]
    public async Task The_runner_reaches_the_driver(string provider, string table)
    {
        var log = new DriverLog();
        await using var source = new DriverSource("Host=fake", log);

        await MigrationRunner.ApplyAsync(source, Provider(provider), [new DropTable(table)]);
        await MigrationRunner.ApplyAsync(source, Provider(provider), [new RenameTable(table, table + "_old")]);
        await MigrationRunner.ApplyAsync(source, Provider(provider), [new DropColumn(table, "version")]);

        Assert.Contains(log.Commands, command => command.Contains("DROP TABLE", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(log.Commands, command => command.Contains("RENAME", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(log.Commands, command => command.Contains("DROP COLUMN", StringComparison.OrdinalIgnoreCase));
    }

    [Theory(DisplayName = "the constraint drop stays refused for the same tables, which is where the permission ends")]
    [MemberData(nameof(Tables))]
    public void DropConstraint_stays_refused(string provider, string table)
    {
        var refusal = Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropConstraint(table, "pk"), Provider(provider)));

        Assert.Equal(LibraryOwnedObjectException.TableKind, refusal.Kind);
    }

    [Fact(DisplayName = "orm_shard_stamp, the SQLite sharding table, is the library's own but not named by the "
        + "owned-name rule: no operation on it is refused, a known limit the docs state")]
    public void The_shard_stamp_table_is_not_named_by_the_rule()
    {
        DdlCompiler.Validate(new DropTable("orm_shard_stamp"), SqliteProvider.Instance);
        DdlCompiler.Validate(new RenameTable("orm_shard_stamp", "stamp_old"), SqliteProvider.Instance);
        DdlCompiler.Validate(new DropConstraint("orm_shard_stamp", "pk"), SqliteProvider.Instance);
    }

    [Theory(DisplayName = "a Reversible migration that holds such an operation has no derived Down: the audit says "
        + "so, except for a rename")]
    [InlineData(Postgres)]
    [InlineData(Sqlite)]
    public void The_audit_reports_the_derived_down(string provider)
    {
        ReversibilityFinding Audit(Node operation) => MigrationOps.Audit(
            MigrationContribution.Of("0009_library_table", Reversibility.Reversible, [operation]), Provider(provider));

        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, Audit(new DropTable("row_history")));
        Assert.Equal(
            ReversibilityFinding.DeclaredReversibleButNotInvertible,
            Audit(new DropColumn("schema_migrations", "version")));
        Assert.Equal(
            ReversibilityFinding.DeclaredReversibleButNotInvertible,
            Audit(new AlterColumn("schema_migrations", "applied_at", Nullable: true)));
        Assert.Equal(ReversibilityFinding.None, Audit(new RenameTable("row_history", "row_history_old")));
    }
}
