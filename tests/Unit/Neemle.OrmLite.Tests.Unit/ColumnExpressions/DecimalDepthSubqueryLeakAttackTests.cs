// Provenance (section 803.8): ORML-280, FULL, round 2. Reviewer-authored source, placed unchanged except for this header line.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class DecimalDepthSubqueryLeakAttackTests
{
    [Fact(DisplayName = "ATTACK-1 a JSON number read inside a subquery under a decimal comparison stays a double read", Skip = "HELD (section 803.8): ORML-524 owes an exact-read context that does not reach a subquery (ORML-280 FULL round 2, finding R3-05, attempt A1)")]
    public void Subquery_under_decimal_comparison_keeps_double_json_read()
    {
        var jsonNumber = new Comparable(new JsonKeyText(new ColumnRef("doc"), new StringLit("n")), JsonValueOrder.Number);
        var inner = new Compare(CompareOp.Less, jsonNumber, new IntLit(5));
        var select = new Select([new IntLit(1)], new TableRef("t"), Where: new Where([inner]));
        var node = new Compare(CompareOp.Less, new ScalarSubquery(select), new DecimalLit(9m));

        var text = SqliteProvider.Instance.CreateSerializer().Fragment(node);

        Assert.Contains("COLLATE orm_decimal", text, StringComparison.Ordinal);
        Assert.Contains("orm_json_number(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("orm_json_number_text(", text, StringComparison.Ordinal);
    }
}
