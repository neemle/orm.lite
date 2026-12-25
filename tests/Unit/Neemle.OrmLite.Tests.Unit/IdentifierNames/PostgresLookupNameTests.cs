using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.IdentifierNames;

public sealed class PostgresLookupNameTests
{
    private static readonly string Kept = new('n', 63);

    private static readonly string Long = new('n', 64);

    private static readonly NodeList Id = NodeList.Of([new ColumnRef("id")]);

    private static ConvertForeignKeyAction Convert(string table = "t", string constraint = "fk") => new(
        table, constraint, Id, "p", Id, ReferentialAction.Cascade, ReferentialAction.NoAction,
        ReferentialAction.NoAction);

    private static ConvertToLiveOnlyIndex LiveOnly(
        bool revert, string table = "t", string total = "ix_total", string live = "ix_live") =>
        new(table, Id, "deleted_at", total, live, false, "v1", revert);

    private static ReconcileIndexes Reconcile(string index = "ix", string table = "t", string guard = "id") => new(
        NodeList.Of([new ReconcileIndex(
            new CreateIndex(index, table, Id, true), NodeList.Of([new ColumnRef(guard)]))]));

    private static readonly Dictionary<string, (Func<string, Node> Build, string Kind)> Lowered = new()
    {
        ["the table of a key conversion"] = (n => Convert(table: n), "table"),
        ["the constraint of a key conversion"] = (n => Convert(constraint: n), "constraint"),
        ["the table of a live-only conversion"] = (n => LiveOnly(false, table: n), "table"),
        ["the total index of a live-only conversion"] = (n => LiveOnly(false, total: n), "index"),
        ["the live index of a live-only conversion"] = (n => LiveOnly(false, live: n), "index"),
        ["the total index of a live-only revert"] = (n => LiveOnly(true, total: n), "index"),
        ["the live index of a live-only revert"] = (n => LiveOnly(true, live: n), "index"),
        ["the table of a soft column"] = (n => new SoftDeleteColumn(n, "v1", false), "table"),
        ["the table of a removed soft column"] = (n => new SoftDeleteColumn(n, "v1", true), "table"),
        ["the source of a rename"] = (n => new RenameTable(n, "u"), "table"),
        ["the index of a reconcile"] = (n => Reconcile(index: n), "index"),
        ["the table of a reconcile"] = (n => Reconcile(table: n), "table"),
        ["a guard column of a reconcile"] = (n => Reconcile(guard: n), "column"),
    };

    public static TheoryData<string> Labels => [.. Lowered.Keys];

    private static string LowerAndSerialize(Node node)
    {
        var lowered = PostgresProvider.Instance.Lower(node);
        IEnumerable<Node> statements = lowered is Script script ? script.Statements : [lowered];
        return string.Join('\n', statements.Select(s => new PostgresSerializer().Serialize(s).Text));
    }

    [Theory(DisplayName = "lowering a 64-byte name that becomes a catalogue lookup key refuses it by its kind")]
    [MemberData(nameof(Labels))]
    public void A_lookup_name_is_held(string label)
    {
        var (build, kind) = Lowered[label];

        var refusal = Assert.Throws<IdentifierTooLongException>(() => PostgresProvider.Instance.Lower(build(Long)));
        var text = LowerAndSerialize(build(Kept));

        Assert.Equal((kind, Long, 64, 63), (refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
        Assert.Contains(Kept, text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the sequence lookups of the unit refuse a 64-byte sequence name by its kind")]
    [InlineData(true)]
    [InlineData(false)]
    public void A_sequence_lookup_is_held(bool create)
    {
        Node Operation(string name) =>
            create ? new CreateSequence(name) : new DropSequence(name) { OnlyIfCreated = true };

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => PostgresSequenceOwnership.Plan(Operation(Long), "v1"));
        var text = new PostgresSerializer().Serialize(PostgresSequenceOwnership.Plan(Operation(Kept), "v1")!).Text;

        Assert.Equal(("sequence", Long), (refusal.Kind, refusal.Name));
        Assert.Contains(Kept, text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the text rule comes before the length rule for a lookup name")]
    public void The_text_rule_comes_first()
    {
        var refusal = Assert.Throws<ArgumentException>(
            () => PostgresProvider.Instance.Lower(new RenameTable(Long + "\0", "u")));

        Assert.Equal("lookup.table", refusal.ParamName);
    }
}
