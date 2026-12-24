using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Sequences;

public sealed class SequenceTableOwnedTests
{
    private const string Table = "orm_sequences";

    private static NodeList One => [new ColumnRef("name")];

    private static ColumnDef Column => new("c", new TypeRef(ColumnType.Text));

    private static readonly Dictionary<string, Func<string, Node>> Changes = new(StringComparer.Ordinal)
    {
        ["CreateTable"] = t => new CreateTable(t, [Column]),
        ["DropTable"] = t => new DropTable(t),
        ["RenameTable from"] = t => new RenameTable(t, "other"),
        ["RenameTable to"] = t => new RenameTable("other", t),
        ["CreateView"] = t => new CreateView(t, new Select(One, new TableRef("other"))),
        ["AddColumn"] = t => new AddColumn(t, Column),
        ["DropColumn"] = t => new DropColumn(t, "c"),
        ["RenameColumn"] = t => new RenameColumn(t, "c", "d"),
        ["AlterColumn"] = t => new AlterColumn(t, "c", Default: new IntLit(1)),
        ["SoftDeleteColumn"] = t => new SoftDeleteColumn(t, "v", false),
        ["CreateIndex"] = t => new CreateIndex("i", t, One),
        ["ConvertToLiveOnlyIndex"] = t => new ConvertToLiveOnlyIndex(t, One, "d", "a", "b", true, "v", false),
        ["AddForeignKey"] = t => new AddForeignKey("k", t, One, "r", One),
        ["ConvertForeignKeyAction"] = t => new ConvertForeignKeyAction(
            t, "k", One, "r", One, ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction),
        ["InsertData"] = t => new InsertData(t, One, [new DataRow([new StringLit("x")])]),
        ["DeleteData"] = t => new DeleteData(t, "name", [new StringLit("x")]),
        ["UpdateData"] = t => new UpdateData(t, [new Assignment(new ColumnRef("name"), new StringLit("x"))], new BoolLit(true)),
        ["DeleteDataWhere"] = t => new DeleteDataWhere(t, new BoolLit(true)),
        ["InsertSelect"] = t => new InsertSelect(t, One, new Select(One, new TableRef("other"))),
        ["DropConstraint"] = t => new DropConstraint(t, "k"),
    };

    public static TheoryData<string> Kinds() => [.. Changes.Keys];

    [Theory(DisplayName = "ORML-609 a migration that changes the sequence table of SQLite is refused by name, in any case")]
    [MemberData(nameof(Kinds))]
    public void A_change_of_the_sequence_table_is_refused(string kind)
    {
        foreach (var table in new[] { Table, "ORM_Sequences" })
        {
            var refusal = Assert.Throws<LibraryOwnedObjectException>(
                () => DdlCompiler.Validate(Changes[kind](table), SqliteProvider.Instance));

            Assert.Equal(("sqlite", table), (refusal.Provider, refusal.Name));
        }
    }

    [Theory(DisplayName = "ORML-609 the same change of any other table is not refused as owned")]
    [MemberData(nameof(Kinds))]
    public void A_change_of_another_table_is_not_owned(string kind)
    {
        var refusal = Record.Exception(
            () => DdlCompiler.Validate(Changes[kind]("orm_sequences_of_mine"), SqliteProvider.Instance));

        Assert.IsNotType<LibraryOwnedObjectException>(refusal);
    }

    [Fact(DisplayName = "ORML-609 PostgreSQL keeps no sequence table, so the name is the user's there")]
    public void PostgreSql_does_not_own_the_name() =>
        DdlCompiler.Validate(new DropColumn(Table, "c"), PostgresProvider.Instance);

    [Theory(DisplayName = "ORML-609 a whole-row read treats the sequence table and the other library tables as the library's")]
    [InlineData("orm_sequences")]
    [InlineData("ORM_SEQUENCES")]
    [InlineData("orm_object_markers")]
    [InlineData("schema_migrations")]
    public void A_whole_row_read_is_owned(string table) =>
        Assert.Equal(TableOwner.Library, new SqliteTableReads(SqliteProvider.Instance).OwnerOf(table));

    private static async Task<IReadOnlyList<object?[]>> AdmitAsync(RoutedCatalog catalog, string table)
    {
        await using var connection = catalog.Connection();
        var target = new SchemaDiffTarget(
            OrmSchema.Of("unit_sequences"), "unit-v1", new("unit-scope", "main", [table]), new(8, 40, 400, 20, 500));
        var read = new SqliteSchemaRead(
            connection, new RoutedCatalog.Transaction(connection), new(target, "sqlite:schema-diff-v1"));
        return await SqliteSchemaAdmission.ValidateAsync(read, CancellationToken.None);
    }

    [Theory(DisplayName = "ORML-609 a schema-diff scope that names the sequence table is refused before the catalogue is read")]
    [InlineData("orm_sequences")]
    [InlineData("ORM_SEQUENCES")]
    public async Task A_schema_diff_scope_of_the_table_is_refused(string table)
    {
        var catalog = new RoutedCatalog(_ => null);

        var refusal = await Assert.ThrowsAsync<SchemaDiffException>(() => AdmitAsync(catalog, table));

        Assert.Equal(SchemaDiffError.Ownership, refusal.Error);
        Assert.Empty(catalog.Executed);
    }

    [Fact(DisplayName = "ORML-609 a schema-diff scope that names a user's table of a like name is admitted")]
    public async Task A_schema_diff_scope_of_another_table_is_admitted() =>
        Assert.Empty(await AdmitAsync(new RoutedCatalog(_ => null), "orm_sequences_of_mine"));
}
