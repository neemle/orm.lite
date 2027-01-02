namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: which collections and which row classes get an orphan binding.
public sealed class OrphanBindingTests
{
    private const string Mark = "[ForeignKey(\"fk_line_order\", ReferentialAction.Cascade)] ";

    private const string Owned = "public Guid PurchaseOrderId { get; set; } ";

    private const string Id = "public Guid Id { get; set; } ";

    private static string Source(string mark, string line, string extra = "") => IndexRun.Usings
        + "[Table(\"purchase_order\")] public class PurchaseOrder { " + Id + mark
        + "public List<OrderLine> OrderLines { get; set; } = new(); }\n"
        + "[Table(\"order_line\")] public class OrderLine { " + line + "}\n" + extra;

    private const string Archive = "[Table(\"archive\")] public class Archive { public Guid Id { get; set; } }\n";

    private static string Entity(int ordinal) => "RegisterEntity (BindOrphan" + ordinal + "())";

    private const string Bound = "RegisterCollection (BindOrphan0(), BindOrphan1(), "
        + "new global::Neemle.OrmLite.OrphanCollectionShape(\"OrderLines\", \"PurchaseOrderId\"))";

    private static void Registers(IndexOutcome run, params string[] calls) => IndexRun.InOrder(
        calls.Select(IndexRun.Flat),
        run.Calls("RegisterEntity", "RegisterCollection").Select(IndexRun.Flat));

    [Fact]
    public void A_collection_owned_through_one_foreign_key_is_bound()
    {
        var run = IndexRun.Generate(Source(Mark, Id + Owned));

        run.Reports();
        Registers(run, Entity(0), Entity(1), Bound);
    }

    [Theory]
    [InlineData("", Id + Owned)]
    [InlineData(Mark, Id + Owned + "[Column(\"PurchaseOrderId\")] public string Note { get; set; } = \"\"; ")]
    [InlineData(Mark, "[Key] " + Owned)]
    public void A_collection_without_a_plain_owning_column_is_not_bound(string mark, string line)
    {
        var run = IndexRun.Generate(Source(mark, line));

        run.Reports();
        Registers(run, Entity(0), Entity(1));
    }

    [Theory]
    [InlineData("")]
    [InlineData(Mark)]
    public void A_column_that_references_another_table_does_not_bind_the_collection(string mark)
    {
        var run = IndexRun.Generate(Source(
            mark,
            Id + Owned + "[Reference(\"PurchaseOrderId\"), "
                + "ForeignKey(\"fk_line_z_archive\", ReferentialAction.Cascade)] public Archive? Archive { get; set; } ",
            Archive));

        run.Reports();
        Registers(run, Entity(0), Entity(1), Entity(2));
    }

    [Fact]
    public void A_collection_whose_owning_member_is_left_out_is_not_bound()
    {
        var source = Source("", Id + "public Guid PurchaseOrderId { get; private set; } ");

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "Guid ", "PurchaseOrderId"), "ORMLITE023",
            "Property 'OrderLine.PurchaseOrderId' cannot be handled by the generated code: its set accessor is "
            + "private, so the generated code cannot assign it when it reads a row; the property is not mapped and no "
            + "loader that reads it is generated. Make the accessor public, internal or init, or mark the property "
            + "[NotAColumn]"));
        Registers(run, Entity(0), Entity(1));
    }

    private static string Lot(string declaration) => IndexRun.Usings + "[Table(\"stock_lot\")] " + declaration;

    [Fact]
    public void A_positional_record_is_bound()
    {
        var run = IndexRun.Generate(Lot(
            "public record StockLot(Guid Id, string LotCode) { public StockLot() : this(Guid.Empty, \"\") { } }"));

        run.Reports();
        Registers(run, Entity(0));
    }

    [Theory]
    [InlineData("public string LotCode { get => _code; set => _code = value; }")]
    [InlineData("public string LotCode { get { return _code; } set { _code = value; } }")]
    public void A_column_with_a_written_accessor_leaves_the_class_unbound(string member)
    {
        var run = IndexRun.Generate(Lot(
            "public class StockLot { public Guid Id { get; set; } private string _code = \"\"; " + member + " }"));

        run.Reports();
        Registers(run);
    }

    [Fact]
    public void A_column_with_accessors_and_an_expression_body_leaves_the_class_unbound()
    {
        var run = IndexRun.Generate(
            Lot("public class StockLot { public Guid Id { get; set; } public string LotCode { get; set; } => \"\"; }"),
            "CS8057");

        run.Reports();
        Registers(run);
    }
}
