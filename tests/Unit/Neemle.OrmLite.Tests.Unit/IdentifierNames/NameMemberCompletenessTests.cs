using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.IdentifierNames;

public sealed class NameMemberCompletenessTests
{
    private enum Sort
    {
        Checked,
        Literal,
        NotAName,
        TextCarrier,
        NoLimit,
    }

    private enum Hand
    {
        SerializerAndLowering,
        LoweringOnly,
    }

    private sealed record Row(Sort Sort, string Why = "", Hand Hand = Hand.SerializerAndLowering, bool Plain = false);

    private static Row Checked(string kind, Hand hand = Hand.SerializerAndLowering, bool plain = false) =>
        new(Sort.Checked, kind, hand, plain);

    private static Row Lowered(string kind) => Checked(kind, Hand.LoweringOnly);

    private static Row Literal(string why) => new(Sort.Literal, why);

    private static Row NotAName(string why) => new(Sort.NotAName, why);

    private static Row Carrier(string why) => new(Sort.TextCarrier, why);

    private static Row SqliteOnly => new(Sort.NoLimit, "SQLite states no identifier limit");

    private const string Approved = "statement text the owner left out of the length rule";

    private static readonly Dictionary<string, Row> Members = new()
    {
        ["ColumnDef.Column"] = Checked("column"),
        ["ForeignKeyDef.Constraint"] = Checked("constraint"),
        ["ForeignKeyDef.ReferencedTable"] = Checked("table"),
        ["CreateTable.Table"] = Checked("table"),
        ["DropTable.Table"] = Checked("table"),
        ["AddColumn.Table"] = Checked("table"),
        ["DropColumn.Table"] = Checked("table"),
        ["DropColumn.Column"] = Checked("column"),
        ["RenameColumn.Table"] = Checked("table"),
        ["RenameColumn.From"] = Checked("column"),
        ["RenameColumn.To"] = Checked("column"),
        ["RenameTable.From"] = Checked("table"),
        ["RenameTable.To"] = Checked("table"),
        ["CreateIndex.Index"] = Checked("index"),
        ["CreateIndex.Table"] = Checked("table"),
        ["DropIndex.Index"] = Checked("index"),
        ["CreateSequence.Sequence"] = Checked("sequence"),
        ["DropSequence.Sequence"] = Checked("sequence"),
        ["CreateView.View"] = Checked("view"),
        ["DropView.View"] = Checked("view"),
        ["AddForeignKey.Constraint"] = Checked("constraint"),
        ["AddForeignKey.Table"] = Checked("table"),
        ["AddForeignKey.ReferencedTable"] = Checked("table"),
        ["DropForeignKey.Constraint"] = Checked("constraint"),
        ["DropForeignKey.Table"] = Checked("table"),
        ["DropConstraint.Table"] = Checked("table"),
        ["DropConstraint.Constraint"] = Checked("constraint"),
        ["UniqueDef.Constraint"] = Checked("constraint"),
        ["CheckDef.Constraint"] = Checked("constraint"),
        ["AddConstraint.Table"] = Checked("table"),
        ["InsertData.Table"] = Checked("table"),
        ["InsertSelect.Table"] = Checked("table"),
        ["DeleteData.Table"] = Checked("table"),
        ["DeleteData.Column"] = Checked("column"),
        ["UpdateData.Table"] = Checked("table"),
        ["DeleteDataWhere.Table"] = Checked("table"),
        ["ConvertForeignKeyAction.Table"] = Lowered("table"),
        ["ConvertForeignKeyAction.Constraint"] = Lowered("constraint"),
        ["ConvertForeignKeyAction.ReferencedTable"] = Lowered("table"),
        ["ConvertToLiveOnlyIndex.Table"] = Lowered("table"),
        ["ConvertToLiveOnlyIndex.SoftColumn"] = Lowered("column"),
        ["ConvertToLiveOnlyIndex.TotalIndex"] = Lowered("index"),
        ["ConvertToLiveOnlyIndex.LiveIndex"] = Lowered("index"),
        ["SoftDeleteColumn.Table"] = Lowered("table"),
        ["AlterColumn.Table"] = Checked("table"),
        ["AlterColumn.Column"] = Checked("column"),
        ["DropTrigger.Table"] = Checked("table"),
        ["DropTrigger.Trigger"] = Checked("trigger"),
        ["DropFunction.Function"] = Checked("function"),
        ["NextValue.Sequence"] = Checked("sequence"),
        ["SetComment.Table"] = Lowered("table"),
        ["SetComment.Column"] = Lowered("column"),
        ["SoftTrashBranch.Table"] = Checked("table"),
        ["SoftTrashBranch.KeyColumn"] = Checked("column"),
        ["SoftTrashBranch.LabelColumn"] = Checked("column"),
        ["SoftTrashBranch.SoftColumn"] = Checked("column"),
        ["SoftTrashBranch.ProjectColumn"] = Checked("column"),
        ["Star.Qualifier"] = Checked("alias"),
        ["AliasRef.Alias"] = Checked("alias", plain: true),
        ["TableRef.Table"] = Checked("table"),
        ["TableRef.Alias"] = Checked("alias", plain: true),
        ["OrderTerm.Collation"] = Checked("collation"),
        ["CommonTable.Table"] = Checked("common table expression"),
        ["Aliased.Alias"] = Checked("alias"),
        ["ColumnRef.Column"] = Checked("column"),
        ["PgRelation.Relation"] = Checked("table"),
        ["PgRelation.Alias"] = Checked("alias"),
        ["PgCall.Function"] = Checked("function"),
        ["PgCreateTrigger.TriggerName"] = Checked("trigger"),
        ["PgCreateTrigger.Table"] = Checked("table"),
        ["PgCreateTrigger.Function"] = Checked("function"),
        ["PgPlainIndex.IndexName"] = Checked("index"),
        ["PgPlainIndex.Table"] = Checked("table"),
        ["PgReplaceConstraint.Table"] = Checked("table"),
        ["PgReplaceConstraint.Dropped"] = Checked("constraint"),
        ["StringLit.Value"] = Literal("a string literal"),
        ["SetComment.Text"] = Literal("the text of a comment"),
        ["SoftTrashBranch.Entity"] = Literal("the entity name written as a text literal"),
        ["ConvertToLiveOnlyIndex.Version"] = Literal("a migration version, stored as a comment text"),
        ["SoftDeleteColumn.Version"] = Literal("a migration version, stored as a comment text"),
        ["CustomFieldRead.Field"] = NotAName("a JSON key literal whose grammar holds it to 63 characters"),
        ["Param.Alias"] = NotAName("a client-side parameter name, rewritten by the driver"),
        ["NamedParam.Parameter"] = NotAName("a client-side parameter name, rewritten by the driver"),
        ["RawSql.ProviderId"] = NotAName("the id of a provider"),
        ["PgComment.ObjectKind"] = NotAName("a keyword from a closed set"),
        ["PgCreateTrigger.Event"] = Carrier("the keywords of the trigger event"),
        ["RawSql.Text"] = Carrier(Approved),
        ["BareLit.Text"] = Carrier(Approved),
        ["PgName.Text"] = Carrier(Approved),
        ["PgCast.Type"] = Carrier(Approved),
        ["PgDeclare.Variable"] = Carrier(Approved),
        ["PgDeclare.Type"] = Carrier(Approved),
        ["PgQuery.Into"] = Carrier(Approved),
        ["PgSetLocal.Setting"] = Carrier(Approved),
        ["PgBlock.Tag"] = Carrier(Approved),
        ["PgDataLiteral.Text"] = Carrier(Approved),
        ["SqliteStored.Text"] = SqliteOnly,
        ["SqlitePragma.Pragma"] = SqliteOnly,
        ["SqlitePragma.Argument"] = SqliteOnly,
        ["SqlitePragma.Value"] = SqliteOnly,
        ["SqliteCreateTableFrom.Table"] = SqliteOnly,
        ["SqliteCreateTableFrom.Tail"] = SqliteOnly,
        ["SqliteCopyRows.From"] = SqliteOnly,
        ["SqliteCopyRows.To"] = SqliteOnly,
        ["SqliteRenameTable.From"] = SqliteOnly,
        ["SqliteRenameTable.To"] = SqliteOnly,
        ["SqliteDropObject.Kind"] = SqliteOnly,
        ["SqliteDropObject.Object"] = SqliteOnly,
        ["SqliteDropObject.Schema"] = SqliteOnly,
        ["SqliteDuplicateKeys.Table"] = SqliteOnly,
    };

    private static NodeList List(params Node[] nodes) => NodeList.Of(nodes);

    private static readonly NodeList Id = List(new ColumnRef("id"));

    private static readonly Select One = new(List(new IntLit(1)));

    private static readonly Dictionary<string, Func<Func<string, string>, Node>> Shapes = new()
    {
        ["ColumnDef"] = n => new ColumnDef(n("Column"), new TypeRef(ColumnType.Text)),
        ["ForeignKeyDef"] = n => new ForeignKeyDef(n("Constraint"), Id, n("ReferencedTable"), Id),
        ["CreateTable"] = n => new CreateTable(n("Table"), List(new ColumnDef("c", new TypeRef(ColumnType.Text)))),
        ["DropTable"] = n => new DropTable(n("Table")),
        ["AddColumn"] = n => new AddColumn(n("Table"), new ColumnDef("c", new TypeRef(ColumnType.Text))),
        ["DropColumn"] = n => new DropColumn(n("Table"), n("Column")),
        ["RenameColumn"] = n => new RenameColumn(n("Table"), n("From"), n("To")),
        ["RenameTable"] = n => new RenameTable(n("From"), n("To")),
        ["CreateIndex"] = n => new CreateIndex(n("Index"), n("Table"), Id),
        ["DropIndex"] = n => new DropIndex(n("Index")),
        ["CreateSequence"] = n => new CreateSequence(n("Sequence")),
        ["DropSequence"] = n => new DropSequence(n("Sequence")),
        ["CreateView"] = n => new CreateView(n("View"), One),
        ["DropView"] = n => new DropView(n("View")),
        ["AddForeignKey"] = n => new AddForeignKey(n("Constraint"), n("Table"), Id, n("ReferencedTable"), Id),
        ["DropForeignKey"] = n => new DropForeignKey(n("Constraint"), n("Table")),
        ["DropConstraint"] = n => new DropConstraint(n("Table"), n("Constraint")),
        ["UniqueDef"] = n => new UniqueDef(n("Constraint"), Id),
        ["CheckDef"] = n => new CheckDef(n("Constraint"), new IsNotNull(new ColumnRef("id"))),
        ["AddConstraint"] = n => new AddConstraint(n("Table"), new UniqueDef("uq", Id)),
        ["InsertData"] = n => new InsertData(n("Table"), Id, List(new DataRow(List(new IntLit(1))))),
        ["InsertSelect"] = n => new InsertSelect(n("Table"), Id, One),
        ["DeleteData"] = n => new DeleteData(n("Table"), n("Column"), List(new IntLit(1))),
        ["UpdateData"] = n => new UpdateData(
            n("Table"), List(new Assignment(new ColumnRef("c"), new IntLit(1))), new BoolLit(true)),
        ["DeleteDataWhere"] = n => new DeleteDataWhere(n("Table"), new BoolLit(true)),
        ["ConvertForeignKeyAction"] = n => new ConvertForeignKeyAction(
            n("Table"), n("Constraint"), Id, n("ReferencedTable"), Id, ReferentialAction.Cascade,
            ReferentialAction.NoAction, ReferentialAction.NoAction),
        ["ConvertToLiveOnlyIndex"] = n => new ConvertToLiveOnlyIndex(
            n("Table"), Id, n("SoftColumn"), n("TotalIndex"), n("LiveIndex"), false, n("Version"), false),
        ["SoftDeleteColumn"] = n => new SoftDeleteColumn(n("Table"), n("Version"), false),
        ["AlterColumn"] = n => new AlterColumn(n("Table"), n("Column"), Nullable: true),
        ["DropTrigger"] = n => new DropTrigger(n("Table"), n("Trigger")),
        ["DropFunction"] = n => new DropFunction(n("Function")),
        ["NextValue"] = n => new NextValue(n("Sequence"), 1),
        ["SetComment"] = n => new SetComment(n("Table"), n("Column"), n("Text")),
        ["SoftTrashBranch"] = n => new SoftTrashBranch(
            n("Entity"), n("Table"), n("KeyColumn"), n("LabelColumn"), n("SoftColumn"), n("ProjectColumn"),
            new Where(List(new IsNotNull(new ColumnRef("id"))))),
        ["Star"] = n => new Star(n("Qualifier")),
        ["AliasRef"] = n => new AliasRef(n("Alias")),
        ["TableRef"] = n => new TableRef(n("Table"), n("Alias")),
        ["OrderTerm"] = n => new OrderTerm(new ColumnRef("id"), false, Collation: n("Collation")),
        ["CommonTable"] = n => new CommonTable(n("Table"), One),
        ["Aliased"] = n => new Aliased(new IntLit(1), n("Alias")),
        ["ColumnRef"] = n => new ColumnRef(n("Column")),
        ["PgRelation"] = n => new PgRelation(n("Relation"), n("Alias")),
        ["PgCall"] = n => new PgCall(n("Function"), NodeList.Empty),
        ["PgCreateTrigger"] = n => new PgCreateTrigger(
            n("TriggerName"), n("Event"), n("Table"), false, n("Function"), NodeList.Empty),
        ["PgPlainIndex"] = n => new PgPlainIndex(n("IndexName"), n("Table"), Id),
        ["PgReplaceConstraint"] = n => new PgReplaceConstraint(
            n("Table"), n("Dropped"), new AddForeignKey("fk", "t", Id, "p", Id)),
        ["StringLit"] = n => new StringLit(n("Value")),
        ["Param"] = n => new Param(0, 1, n("Alias")),
        ["NamedParam"] = n => new NamedParam(n("Parameter"), 1),
        ["RawSql"] = n => new RawSql(null, n("Text")),
        ["BareLit"] = n => new BareLit(n("Text")),
        ["PgName"] = n => new PgName(n("Text")),
        ["PgCast"] = n => new PgCast(new IntLit(1), n("Type")),
        ["PgDeclare"] = n => new PgDeclare(n("Variable"), n("Type")),
        ["PgQuery"] = n => new PgQuery(List(new IntLit(1)), new PgName("t"), Into: n("Into")),
        ["PgSetLocal"] = n => new PgSetLocal(n("Setting"), new IntLit(1)),
        ["PgBlock"] = n => new PgBlock(n("Tag"), NodeList.Empty, NodeList.Empty),
        ["PgDataLiteral"] = n => new PgDataLiteral(n("Text")),
    };

    private static string TypeOf(string member) => member[..member.IndexOf('.')];

    private static string MemberOf(string member) => member[(member.IndexOf('.') + 1)..];

    private static Node Build(string member, string probe) =>
        Shapes[TypeOf(member)](name => name == MemberOf(member) ? probe : "x");

    private static IEnumerable<string> Of(Sort sort) => Members.Where(m => m.Value.Sort == sort).Select(m => m.Key);

    public static TheoryData<string> CheckedMembers => [.. Of(Sort.Checked)];

    public static TheoryData<string> UncheckedMembers =>
    [
        .. Members.Where(m => m.Value.Sort is Sort.Literal or Sort.NotAName or Sort.TextCarrier)
            .Select(m => m.Key)
            .Except(["CustomFieldRead.Field", "RawSql.ProviderId", "PgComment.ObjectKind"]),
    ];

    private static readonly ISqlProvider Postgres = PostgresProvider.Instance;

    private static Action[] CompileRoutes(Node node) =>
    [
        () => DdlCompiler.Validate(node, Postgres),
        () => DdlCompiler.Compile(node, Postgres),
        () => StatementCompiler.Compile(node, Postgres, StatementKind.Ddl),
    ];

    private static IEnumerable<Action> WritingRoutes(Node node) =>
        Postgres.Lower(node) is Script ? CompileRoutes(node).SkipLast(1) : CompileRoutes(node);

    private static void Lowering(Node node)
    {
        var lowered = Postgres.Lower(node);
        IEnumerable<Node> statements = lowered is Script script ? script.Statements : [lowered];
        foreach (var statement in statements) new PostgresSerializer().Serialize(statement);
    }

    private static Action[] HandRoutes(Node node, Hand hand) =>
        hand == Hand.LoweringOnly
            ? [() => Lowering(node)]
            : [() => new PostgresSerializer().Serialize(node), () => Lowering(node)];

    private static void Accepts(Action route, bool mayRefuseAsUnquoted)
    {
        var refusal = Record.Exception(route);
        if (mayRefuseAsUnquoted && refusal is ArgumentException) return;
        Assert.Null(refusal);
    }

    private static void Sqlite(Node node)
    {
        var refusal = Record.Exception(() => DdlCompiler.Validate(node, SqliteProvider.Instance));
        Assert.IsNotType<IdentifierTooLongException>(refusal);
    }

    [Fact(DisplayName = "every string member of every node of the library is classified, and every row has a member")]
    public void Every_member_is_classified()
    {
        Assembly[] assemblies = [typeof(Node).Assembly, typeof(PostgresProvider).Assembly, typeof(SqliteProvider).Assembly];
        var found = assemblies.SelectMany(a => a.GetTypes())
            .Where(t => !t.IsAbstract && typeof(Node).IsAssignableFrom(t))
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType == typeof(string) && p.Name != nameof(Node.Name))
                .Select(p => t.Name + "." + p.Name))
            .Order(StringComparer.Ordinal);

        Assert.Equal(Members.Keys.Order(StringComparer.Ordinal), found);
    }

    [Theory(DisplayName = "a checked member refuses 64 bytes on every compile route by its kind and accepts 63")]
    [MemberData(nameof(CheckedMembers))]
    public void A_checked_member_is_held_on_the_compile_routes(string member)
    {
        var row = Members[member];
        var narrow = new string('n', 64);
        var wide = new string('é', 32);

        foreach (var probe in new[] { narrow, wide })
            foreach (var route in CompileRoutes(Build(member, probe)))
            {
                var refusal = Assert.Throws<IdentifierTooLongException>(route);
                Assert.Equal((row.Why, probe, 64, 63), (refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
            }

        foreach (var route in WritingRoutes(Build(member, narrow[1..]))) Accepts(route, false);
        foreach (var route in WritingRoutes(Build(member, new string('é', 31) + "a"))) Accepts(route, row.Plain);
        Sqlite(Build(member, narrow));
    }

    [Theory(DisplayName = "a checked member refuses 64 bytes through the serializer and the lowering on their own")]
    [MemberData(nameof(CheckedMembers))]
    public void A_checked_member_is_held_on_the_hand_driven_routes(string member)
    {
        var narrow = new string('n', 64);

        foreach (var route in HandRoutes(Build(member, narrow), Members[member].Hand))
            Assert.Equal(narrow, Assert.Throws<IdentifierTooLongException>(route).Name);

        foreach (var route in HandRoutes(Build(member, narrow[1..]), Members[member].Hand)) Accepts(route, false);
    }

    [Theory(DisplayName = "a member that is not a name is not refused for its length on any route")]
    [MemberData(nameof(UncheckedMembers))]
    public void A_member_that_is_not_a_name_is_not_held(string member)
    {
        var node = Build(member, new string('n', 80));

        DdlCompiler.Validate(node, Postgres);
        StatementCompiler.Compile(node, Postgres, StatementKind.Ddl);
        Lowering(node);
    }

    public static TheoryData<string, string> Subjects => new()
    {
        { "TRIGGER", "trigger" },
        { "INDEX", "index" },
        { "SEQUENCE", "sequence" },
        { "TABLE", "table" },
        { "VIEW", "view" },
        { "MATERIALIZED VIEW", "view" },
    };

    [Theory(DisplayName = "the name a comment holds as statement text is held by the kind of the commented object")]
    [MemberData(nameof(Subjects))]
    public void A_comment_subject_name_is_held(string objectKind, string kind)
    {
        Node Comment(string name) => new PgComment(objectKind, new PgName(name), null, new NullLit());
        var narrow = new string('n', 64);

        foreach (var route in CompileRoutes(Comment(narrow)))
        {
            var refusal = Assert.Throws<IdentifierTooLongException>(route);
            Assert.Equal((kind, narrow), (refusal.Kind, refusal.Name));
        }

        foreach (var route in HandRoutes(Comment(narrow), Hand.SerializerAndLowering))
            Assert.Throws<IdentifierTooLongException>(route);
        foreach (var route in WritingRoutes(Comment(narrow[1..]))) Accepts(route, false);
    }

    [Fact(DisplayName = "every node with every name at exactly 63 bytes compiles and lowers on PostgreSQL")]
    public void Every_name_at_the_limit_is_written()
    {
        foreach (var type in Of(Sort.Checked).Select(TypeOf).Distinct())
        {
            var node = Shapes[type](name => Members[type + "." + name].Sort == Sort.Checked
                ? (name + new string('n', 63))[..63]
                : "x");

            DdlCompiler.Compile(node, Postgres);
            Lowering(node);
        }
    }

    [Fact(DisplayName = "the SQLite nodes are left out of the rule because SQLite states no identifier limit")]
    public void Sqlite_states_no_limit()
    {
        Assert.Null(SqliteProvider.Instance.Capabilities.MaxIdentifierBytes);
    }
}
