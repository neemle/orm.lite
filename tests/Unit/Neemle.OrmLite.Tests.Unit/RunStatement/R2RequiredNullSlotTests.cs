// Provenance (ORML-290, FULL, round 2): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed: ORML-382 owes the fix (a null NodeList or required Node slot is refused by owner and member).
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// MINOR | INTRODUCED gap in the new named-refusal boundary.
// Scenario: null NodeList properties throw inside Children(), before Refuse
// receives a child. CaseWhen.Children() instead silently drops null Condition
// and Result, and serialization subsequently dereferences them.
// These Children() implementations are PRE-EXISTING.
// Source: src/Runtime/StatementShape.cs:126;
//         src/Runtime/Nodes/Expressions.cs (CaseWhen.Children).
// Smallest fix: validate required Node/NodeList properties after the library
// type check and before Children(); preserve required CaseWhen children.
// HEAD throws NullReferenceException instead of the named ArgumentException.
public sealed class R2RequiredNullSlotTests
{
    private const string Held = "HELD (section 803.8): ORML-382 owes the fix: a null NodeList or required Node slot is refused by owner and member (ORML-290 FULL round 2).";

    private static readonly string[] Members =
    [
        "Select.Columns",
        "OrderBy.Terms",
        "Where.Terms",
        "InList.Items",
        "Call.Arguments",
        "ValuesRow.Values",
        "Returning.Columns",
        "ConflictUpdate.Assignments",
        "Conflict.Target",
        "Insert.Columns",
        "Insert.Rows",
        "Update.Assignments",
        "With.Tables",
        "DataRow.Values",
        "InsertData.Columns",
        "InsertData.Rows",
        "DeleteData.Values",
        "JsonArrayContainsAny.Values",
        "OptionRank.Options",
        "CaseWhen.Condition",
        "CaseWhen.Result",
    ];

    public static IEnumerable<object[]> Cases()
    {
        foreach (var engine in new[] { "postgres", "sqlite" })
        foreach (var where in engine == "postgres"
                     ? new[] { "context", "unit" }
                     : new[] { "context" })
        foreach (var member in Members)
        foreach (var rows in new[] { false, true })
            yield return new object[] { engine, where, member, rows };
    }

    private static Node Malformed(string member) => member switch
    {
        "Select.Columns" => new Select(null!),
        "OrderBy.Terms" => new OrderBy(null!),
        "Where.Terms" => new Where(null!),
        "InList.Items" => new InList(new IntLit(1), null!),
        "Call.Arguments" => new Call(Fn.Count, null!),
        "ValuesRow.Values" => new ValuesRow(null!),
        "Returning.Columns" => new Returning(null!),
        "ConflictUpdate.Assignments" => new ConflictUpdate(null!),
        "Conflict.Target" => new Conflict(null!),
        "Insert.Columns" => new Insert(
            new TableRef("t"), null!, [new ValuesRow([new IntLit(1)])]),
        "Insert.Rows" => new Insert(
            new TableRef("t"), [new ColumnRef("id")], null!),
        "Update.Assignments" => new Update(new TableRef("t"), null!),
        "With.Tables" => new With(null!),
        "DataRow.Values" => new DataRow(null!),
        "InsertData.Columns" => new InsertData(
            "t", null!, [new DataRow([new IntLit(1)])]),
        "InsertData.Rows" => new InsertData(
            "t", [new ColumnRef("id")], null!),
        "DeleteData.Values" => new DeleteData("t", "id", null!),
        "JsonArrayContainsAny.Values" => new JsonArrayContainsAny(
            new StringLit("{}"), new StringLit("k"), null!),
        "OptionRank.Options" => new OptionRank(null!, new StringLit("x")),
        "CaseWhen.Condition" => new CaseWhen(null!, new IntLit(1)),
        "CaseWhen.Result" => new CaseWhen(new BoolLit(true), null!),
        _ => throw new ArgumentOutOfRangeException(nameof(member))
    };

    [Theory(Skip = Held)]
    [MemberData(nameof(Cases))]
    public async Task Required_null_slots_are_refused_by_owner_and_member(
        string engine, string where, string member, bool rows)
    {
        ISqlProvider provider = engine == "postgres"
            ? PostgresProvider.Instance
            : SqliteProvider.Instance;

        await using var open = await OpenTarget.OpenAsync(where, provider);
        var opened = open.Store.Opened;
        var malformed = Malformed(member);

        Node tree = malformed is Select or Insert or Update
            or InsertData or DeleteData
            ? malformed
            : new Select([malformed]);

        var error = await Record.ExceptionAsync(async () =>
        {
            if (rows)
                await open.Target.RowsAsync(tree, _ => 0);
            else
                await open.Target.ScalarAsync<long>(tree);
        });

        Assert.Empty(open.Store.Commands);
        Assert.Equal(opened, open.Store.Opened);

        var refusal = Assert.IsAssignableFrom<ArgumentException>(error);
        Assert.Equal("statement", refusal.ParamName);
        Assert.Contains(member, refusal.Message, StringComparison.Ordinal);
    }
}
