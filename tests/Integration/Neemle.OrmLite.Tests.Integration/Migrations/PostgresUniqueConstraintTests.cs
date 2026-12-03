using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-286 on a real PostgreSQL: a composite key and named UNIQUE constraints in CreateTable, and the add to an existing table,
// which is one native statement that builds the backing index; the guarded add reads pg_constraint inside the unit.
public sealed class PostgresUniqueConstraintTests
{
    private static async Task Run(Func<UniqueConstraintScenario, Task> body)
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);
        await body(new UniqueConstraintScenario(source, PostgresProvider.Instance, () => new NpgsqlConnection(database), null));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a composite key keeps the call order as key positions, refuses a repeated pair (named <table>_pkey) and takes a pair that differs in one column; the lookup finds <table>_pkey")]
    public Task Composite_key() => Run(s => s.CompositeKeyAsync());

    [SkippableFact(DisplayName = "PostgreSQL: the key positions of a three-column key follow the call order, not the declaration order")]
    public Task Key_position() => Run(s => s.KeyPositionFollowsCallOrderAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a named UNIQUE constraint in CreateTable is found by name, refuses a repeated tuple by name, lets NULL tuples repeat and keeps its column order in pg_constraint.conkey")]
    public Task Unique_in_create_table() => Run(s => s.UniqueInCreateTableAsync());

    [SkippableFact(DisplayName = "PostgreSQL: AddUniqueConstraint adds the constraint natively over rows, keeps the other constraints, indexes and child foreign keys, and enforces it")]
    public Task Add_over_rows() => Run(s => s.AddOverRowsAsync());

    [SkippableFact(DisplayName = "PostgreSQL: the single-column add and the list add write the columns in the order given")]
    public Task Add_single_and_order() => Run(s => s.AddSingleColumnAndOrderAsync());

    [SkippableFact(DisplayName = "PostgreSQL: rows that repeat the tuple, a name any constraint carries, an undeclared column and an absent table each fail and change nothing")]
    public Task Refusals() => Run(s => s.RefusalsChangeNothingAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a name that another relation of the schema carries is the server's error and changes nothing")]
    public Task Name_held_by_another_relation() => Run(s => s.NameHeldByAnotherRelationAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a guarded add of a present name of any kind is a no-op, and the same add run twice, and twice in one migration, changes nothing more")]
    public Task Guarded() => Run(s => s.GuardedAsync());

    [SkippableFact(DisplayName = "PostgreSQL: the derived Down of a plain add drops the constraint and its backing index; a guarded add has no Down and its revert is refused")]
    public Task Derived_down() => Run(s => s.DerivedDownAsync());

    [SkippableFact(DisplayName = "PostgreSQL: the kind-checked inverse refuses a name that carries another kind, with and without ifExists, and drops a unique constraint")]
    public Task Kind_checked_inverse() => Run(s => s.KindCheckedInverseAsync());

    [SkippableFact(DisplayName = "PostgreSQL: DropConstraint of a constraint made by CreateTable and of one made by the add drops both and their backing indexes")]
    public Task Drop_of_made_constraints() => Run(s => s.DropOfMadeConstraintsAsync());

    [SkippableFact(DisplayName = "PostgreSQL: the add on the library's own tables is refused by name")]
    public Task Library_tables() => Run(s => s.LibraryTablesAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a foreign key over two columns references a composite key and a unique constraint made by the builder")]
    public Task Foreign_keys() => Run(s => s.ForeignKeysToBuilderKeysAsync());
}
