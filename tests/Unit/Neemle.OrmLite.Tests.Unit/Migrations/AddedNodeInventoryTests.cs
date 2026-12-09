using System.Text.RegularExpressions;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class AddedNodeInventoryTests
{
    private const string NotAnOperation = "an expression, read or query node, not a migration operation";

    private const string NoFixedNeed = "needs nothing until an argument asks for it; the run-time refusal holds";

    private static readonly NodeList One = NodeList.Of([new ColumnRef("a")]);

    private static readonly CreateIndex PlainIndex = new("i", "t", One);

    private static readonly UniqueDef Unique = new("u", One);

    private static readonly Select Rows = new(One);

    private static readonly Dictionary<string, (string Source, Node Node)> Reported = new()
    {
        ["CreateSequence"] = ("new CreateSequence(\"s\")", new CreateSequence("s")),
        ["DropSequence"] = ("new DropSequence(\"s\")", new DropSequence("s")),
        ["DropFunction"] = ("new DropFunction(\"f\")", new DropFunction("f")),
        ["SetComment"] = ("new SetComment(\"t\", null, \"c\")", new SetComment("t", null, "c")),
        ["AlterColumn"] = ("new AlterColumn(\"t\", \"c\")", new AlterColumn("t", "c")),
        ["AddForeignKey"] = (
            "new AddForeignKey(\"k\", \"t\", NodeList.Empty, \"r\", NodeList.Empty)",
            new AddForeignKey("k", "t", One, "r", One)),
        ["DropForeignKey"] = ("new DropForeignKey(\"k\", \"t\")", new DropForeignKey("k", "t")),
        ["DropConstraint"] = ("new DropConstraint(\"t\", \"k\")", new DropConstraint("t", "k")),
        ["AddConstraint"] = (
            "new AddConstraint(\"t\", new UniqueDef(\"u\", NodeList.Empty))", new AddConstraint("t", Unique)),
        ["ConvertForeignKeyAction"] = (
            "new ConvertForeignKeyAction(\"t\", \"k\", NodeList.Empty, \"r\", NodeList.Empty, "
            + "ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction)",
            new ConvertForeignKeyAction(
                "t", "k", One, "r", One,
                ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction)),
        ["CreateView"] = ("new CreateView(\"v\", null!)", new CreateView("v", Rows)),
        ["SoftDeleteColumn"] = ("new SoftDeleteColumn(\"t\", \"v\", false)", new SoftDeleteColumn("t", "v", false)),
        ["ConvertToLiveOnlyIndex"] = (
            "new ConvertToLiveOnlyIndex(\"t\", NodeList.Empty, \"d\", \"a\", \"b\", true, \"v\", false)",
            new ConvertToLiveOnlyIndex("t", One, "d", "a", "b", true, "v", false)),
        ["RowHistoryFunction"] = ("new RowHistoryFunction(\"a\")", new RowHistoryFunction("a")),
        ["RowHistoryInstall"] = (
            "new RowHistoryInstall(\"a\", NodeList.Empty)", new RowHistoryInstall("a", NodeList.Empty)),
        ["SessionLock"] = (
            "new SessionLock(SessionLockOp.Wait, null!)", new SessionLock(SessionLockOp.Wait, new ColumnRef("k"))),
        ["ReconcileIndex"] = (
            "new ReconcileIndex(new CreateIndex(\"i\", \"t\", NodeList.Empty), NodeList.Empty)",
            new ReconcileIndex(PlainIndex, One)),
        ["ReconcileIndexes"] = ("new ReconcileIndexes(NodeList.Empty)", new ReconcileIndexes(NodeList.Empty)),
    };

    private static readonly Dictionary<string, string> Exempt = new()
    {
        ["CreateIndex"] = NoFixedNeed,
        ["DropView"] = NoFixedNeed,
        ["TypeRef"] = "the type of a column definition, never added by itself; its need follows its Kind",
        ["HistoryRevertUpdate"] = "a history write of a unit of work, not a migration operation",
        ["NamedLock"] = "a lock of a unit of work, not a migration operation",
        ["Returning"] = "a clause of a write statement, not a migration operation",
        ["Conflict"] = "a clause of a write statement, not a migration operation",
        ["HistoryChangedKeys"] = NotAnOperation,
        ["HistoryStateQuery"] = NotAnOperation,
        ["HistorySoftDeleteLookup"] = NotAnOperation,
        ["ExistingTablesQuery"] = NotAnOperation,
        ["ConstraintColumnsOf"] = NotAnOperation,
        ["With"] = NotAnOperation,
        ["CountFiltered"] = NotAnOperation,
        ["Cast"] = NotAnOperation,
        ["DecimalLit"] = NotAnOperation,
        ["NewUuid"] = NotAnOperation,
        ["RowLock"] = NotAnOperation,
        ["AnyOf"] = NotAnOperation,
        ["NullSafeEquals"] = NotAnOperation,
        ["Comparable"] = NotAnOperation,
        ["JsonKeyText"] = NotAnOperation,
        ["JsonKeyExists"] = NotAnOperation,
        ["JsonArrayContainsString"] = NotAnOperation,
        ["JsonArrayContainsAny"] = NotAnOperation,
        ["OptionRank"] = NotAnOperation,
        ["MovedNumberOrEpochMillis"] = NotAnOperation,
        ["CustomFieldRead"] = NotAnOperation,
        ["CustomFieldOperand"] = NotAnOperation,
        ["ClockPlusMinutes"] = NotAnOperation,
        ["JsonDocumentOrEmpty"] = NotAnOperation,
        ["JsonConcat"] = NotAnOperation,
        ["JsonRemoveKey"] = NotAnOperation,
        ["JsonObjectOf"] = NotAnOperation,
        ["JsonIntOrZero"] = NotAnOperation,
    };

    public static IEnumerable<object[]> ReportedNodes() => Reported.Keys.Select(name => new object[] { name });

    [Fact(DisplayName = "every node type that states a need is either reported at Add or exempt with a reason")]
    public void Every_node_with_a_need_is_placed()
    {
        var stating = typeof(Node).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(Node)))
            .Where(t => t.GetMethod(nameof(Node.Requires), Type.EmptyTypes)!.DeclaringType != typeof(Node))
            .Select(t => t.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(Reported.Keys.Concat(Exempt.Keys).Order(StringComparer.Ordinal), stating);
        Assert.All(Exempt.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }

    [Theory(DisplayName = "the build reports for an added node exactly the capabilities the node requires")]
    [MemberData(nameof(ReportedNodes))]
    public async Task The_report_matches_the_node(string name)
    {
        var (source, node) = Reported[name];

        Assert.Equal(name, node.GetType().Name);
        Assert.NotEmpty(node.Requires());
        Assert.Equal(Names(node.Requires()), await ReportedFor(name, source));
    }

    [Theory(DisplayName = "an exemption for want of a fixed need holds for the node without its optional arguments")]
    [InlineData("CreateIndex")]
    [InlineData("DropView")]
    public void A_node_without_a_fixed_need_requires_nothing(string name)
    {
        Node plain = name == "CreateIndex" ? PlainIndex : new DropView("v");

        Assert.Equal(NoFixedNeed, Exempt[name]);
        Assert.Empty(plain.Requires());
    }

    public static TheoryData<string, string, Node, Capability> ArgumentNeeds() => new()
    {
        {
            "AddConstraint",
            "new AddConstraint(\"t\", new UniqueDef(\"u\", NodeList.Empty)) { IfNotExists = true }",
            new AddConstraint("t", Unique) { IfNotExists = true }, Capability.CatalogGuard
        },
        {
            "AddForeignKey",
            "new AddForeignKey(\"k\", \"t\", NodeList.Empty, \"r\", NodeList.Empty) { IfNotExists = true }",
            new AddForeignKey("k", "t", One, "r", One) { IfNotExists = true }, Capability.CatalogGuard
        },
        {
            "CreateView", "new CreateView(\"v\", null!) { Materialized = true }",
            new CreateView("v", Rows) { Materialized = true }, Capability.MaterializedView
        },
        {
            "ReconcileIndex",
            "new ReconcileIndex(new CreateIndex(\"i\", \"t\", NodeList.Empty, false, new Where(NodeList.Empty)), "
            + "NodeList.Empty)",
            new ReconcileIndex(PlainIndex with { Where = new Where(One) }, One), Capability.PartialIndex
        },
    };

    [Theory(DisplayName = "a need that an argument adds is left to the run-time refusal")]
    [MemberData(nameof(ArgumentNeeds))]
    public async Task An_argument_need_is_not_reported(string name, string source, Node node, Capability added)
    {
        Assert.Contains(added, node.Requires());
        Assert.Equal(Names(node.Requires().Where(c => c != added)), await ReportedFor(name, source));
    }

    private static IEnumerable<string> Names(IEnumerable<Capability> capabilities) =>
        capabilities.Select(c => c.ToString()).Order(StringComparer.Ordinal).ToList();

    private static async Task<List<string>> ReportedFor(string name, string source)
    {
        var found = await FamilyDiagnostics.CapabilityFindings("b.Add(" + source + ");", null);

        var pattern = "^'new " + name + "' needs the (\\w+) capability";
        return found.Select(message =>
        {
            var match = Regex.Match(message, pattern);
            Assert.True(match.Success, message);
            return match.Groups[1].Value;
        }).Order(StringComparer.Ordinal).ToList();
    }
}
