// Provenance (ORML-290, FULL, round 1): reviewer-authored, placed unchanged except this header (the Held constant
// and its Skip are gone with ORML-375: NUL and unpaired surrogates in names, literals and escape characters are
// refused by SqlWriter, ORML-367).
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// MINOR | PRE-EXISTING serializer defect, exposed through the new entry points.
// Source: src/Sql/SqlWriter.cs:30 and :63;
//         src/Runtime/StatementShape.cs:96.
// Quoting does not make NUL or malformed UTF-16 valid SQL transport text.
// Depending on the engine/driver these produce rejection, truncation or
// replacement, rather than faithfully representing the supplied token.
// This is an invalid-text admission finding, not a demonstrated quote breakout.
//
// Fix: reject NUL and unpaired surrogates in SQL-text-bearing members before
// issuing a command. Do not apply an identifier rule to bound Param.Value.
//
// These cases intentionally cover only currently admitted quoted surfaces.
// The plain-name surfaces already reject these characters.
public sealed class InvalidSqlTextCharacterTests
{
    private static readonly string[] Members =
    [
        "Aliased.Alias",
        "ColumnRef.Column",
        "CommonTable.Table",
        "DeleteData.Column",
        "DeleteData.Table",
        "ILike.Escape",
        "InsertData.Table",
        "Like.Escape",
        "OrderTerm.Collation",
        "Star.Qualifier",
        "StringLit.Value",
        "TableRef.Table"
    ];

    public static IEnumerable<object[]> Cases()
    {
        foreach (var engine in new[] { "postgres", "sqlite" })
        foreach (var member in Members)
        foreach (var codeUnit in new[] { 0, 0xD800, 0xDC00 })
        foreach (var compiled in new[] { false, true })
            yield return new object[] { engine, member, codeUnit, compiled };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Invalid_text_is_refused_before_it_reaches_a_command(
        string engine, string member, int codeUnit, bool compiled)
    {
        ISqlProvider provider = engine == "sqlite"
            ? SqliteProvider.Instance
            : PostgresProvider.Instance;
        await using var open = await OpenTarget.OpenAsync("context", provider);

        var character = (char)codeUnit;
        var text = "x" + character + "y";
        var tree = Build(member, text, character);
        var write = tree is InsertData or DeleteData;

        await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
        {
            if (compiled)
            {
                var statement = StatementCompiler.Compile(
                    tree, provider,
                    write ? StatementKind.Write : StatementKind.Read);
                if (write)
                    await open.Target.ExecuteAsync(statement);
                else
                    await open.Target.RowsAsync(statement, _ => 0);
            }
            else
            {
                if (write)
                    await open.Target.ExecuteAsync(tree);
                else
                    await open.Target.RowsAsync(tree, _ => 0);
            }
        });

        Assert.Empty(open.Store.Commands);
        Assert.Equal(0, open.Store.Opened);
    }

    private static Node Build(string member, string text, char character) =>
        member switch
        {
            "Aliased.Alias" =>
                new Select([new Aliased(new IntLit(1), text)]),

            "ColumnRef.Column" =>
                new Select([new ColumnRef(text)], new TableRef("t")),

            "CommonTable.Table" =>
                new Select(
                    [new IntLit(1)],
                    With: new With([
                        new CommonTable(text, new Select([new IntLit(1)]))
                    ])),

            "DeleteData.Column" =>
                new DeleteData("t", text, [new IntLit(1)]),

            "DeleteData.Table" =>
                new DeleteData(text, "id", [new IntLit(1)]),

            "ILike.Escape" =>
                new Select([
                    new ILike(
                        new StringLit("a"), new StringLit("a"), character)
                ]),

            "InsertData.Table" =>
                new InsertData(
                    text, [new ColumnRef("id")],
                    [new DataRow([new IntLit(1)])]),

            "Like.Escape" =>
                new Select([
                    new Like(
                        new StringLit("a"), new StringLit("a"), character)
                ]),

            "OrderTerm.Collation" =>
                new Select(
                    [new ColumnRef("id")],
                    new TableRef("t"),
                    OrderBy: new OrderBy([
                        new OrderTerm(
                            new ColumnRef("id"), false, Collation: text)
                    ])),

            "Star.Qualifier" =>
                new Select([new Star(text)], new TableRef(text)),

            "StringLit.Value" =>
                new Select([new StringLit(text)]),

            "TableRef.Table" =>
                new Select([new IntLit(1)], new TableRef(text)),

            _ => throw new ArgumentOutOfRangeException(nameof(member))
        };
}
