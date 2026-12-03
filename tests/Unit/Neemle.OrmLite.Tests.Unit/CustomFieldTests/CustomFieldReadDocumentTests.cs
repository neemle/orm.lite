using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// §803 reviewer test (ORML-311, section 803 FULL, round 1, F2). ORML-311 AC4 on the Unit tier: the document of a CustomFieldRead is checked on every path that builds the node, as
/// the field name already is, so a with-expression cannot leave a node whose child is null and whose serializer fails
/// with a NullReferenceException instead of naming the member.
/// </summary>
public sealed class CustomFieldReadDocumentTests
{
    private static string Postgres(Node node) => PostgresProvider.Instance.CreateSerializer().Fragment(node);

    private static string Sqlite(Node node) => SqliteProvider.Instance.CreateSerializer().Fragment(node);

    [Fact(DisplayName = "ORML-311 AC4 a with-expression cannot leave a CustomFieldRead without its document, on either serializer")]
    public void A_with_expression_cannot_clear_the_document()
    {
        var read = new CustomFieldRead(new ColumnRef("d"), "n", CustomFieldKind.Text);

        var postgres = Assert.Throws<ArgumentNullException>(
            () => Postgres(read with { Document = null! }));
        Assert.Contains("Document", postgres.Message, StringComparison.Ordinal);

        Assert.Throws<ArgumentNullException>(() => Sqlite(read with { Document = null! }));
    }
}
