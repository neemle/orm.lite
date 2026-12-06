using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// ORML-376 AC1 (section 803 FULL, F6-A1): StatementCompiler.Compile refuses an over-limit name. The three set-based
// write roots (UpdateData, DeleteDataWhere, InsertSelect) name their table in a string member, not a child node, so
// NameRules.Written has a line for each.
public sealed class TypedStatementWriteRootLimitTests
{
    private static readonly string At = new('t', 63);

    private static readonly string Over = new('t', 64);

    public static TheoryData<string> Roots() => new() { { "update" }, { "delete where" }, { "insert select" } };

    private static Node Root(string shape, string table) => shape switch
    {
        "update" => new UpdateData(
            table, [new Assignment(new ColumnRef("n"), new IntLit(1))], new Where([new BoolLit(true)])),
        "delete where" => new DeleteDataWhere(table, new Where([new BoolLit(true)])),
        _ => new InsertSelect(
            table, [new ColumnRef("n")], new Select([new ColumnRef("n")], new TableRef("src"))),
    };

    [Theory(DisplayName = "ORML-376 StatementCompiler.Compile refuses the table of a set-based write root at 64 "
        + "bytes and keeps 63")]
    [MemberData(nameof(Roots))]
    public void Compile_holds_the_write_root_table_to_the_limit(string shape)
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => StatementCompiler.Compile(Root(shape, Over), PostgresProvider.Instance, StatementKind.Write));

        Assert.Equal(("postgres", "table", Over, 64, 63),
            (refusal.Provider, refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
        Assert.Contains(
            At,
            StatementCompiler.Compile(Root(shape, At), PostgresProvider.Instance, StatementKind.Write).Text,
            StringComparison.Ordinal);
    }
}
