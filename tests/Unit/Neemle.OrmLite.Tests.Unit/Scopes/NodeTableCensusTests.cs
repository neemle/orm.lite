using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Scopes;

public sealed class NodeTableCensusTests
{
    private const string Orm = "scope_versioned";

    private static readonly string[] Both = [nameof(SqliteProvider), nameof(PostgresProvider)];

    private static readonly string[] Lite = [nameof(SqliteProvider)];

    private static readonly string[] Pg = [nameof(PostgresProvider)];

    private static TableRef Versioned => new(Orm);

    private static NodeList Names => [new ColumnRef("name")];

    private static Node Always => new Compare(CompareOp.Equal, new IntLit(1), new IntLit(1));

    private static Select Stored => new(Names, Versioned);

    private static Select Plain(Node condition) => new([new IntLit(1)], new TableRef("scope_plain"), new Where([condition]));

    private static Assignment Rename => new(new ColumnRef("name"), new StringLit("x"));

    private static Insert Upsert => new(
        Versioned, [new ColumnRef("id")], [new ValuesRow([new IntLit(1)])],
        new Conflict([new ColumnRef("id")], null, new ConflictUpdate([Rename])));

    private static readonly (Type Type, string[] Providers, Func<Node> Sample)[] Reads =
    [
        (typeof(Select), Both, () => Stored),
        (typeof(InnerJoin), Both, () => new Select([new IntLit(1)], new TableRef("scope_plain", "p"),
            Joins: [new InnerJoin(new TableRef(Orm, "v"), new Compare(CompareOp.Equal, new IntLit(1), new IntLit(1)))])),
        (typeof(LeftJoin), Both, () => new Select([new IntLit(1)], new TableRef("scope_plain", "p"),
            Joins: [new LeftJoin(new TableRef(Orm, "v"), new Compare(CompareOp.Equal, new IntLit(1), new IntLit(1)))])),
        (typeof(InSubquery), Both, () => Plain(new InSubquery(new ColumnRef("name"), Stored))),
        (typeof(Exists), Both, () => Plain(new Exists(Stored))),
        (typeof(ScalarSubquery), Both, () => new Select([new ScalarSubquery(Stored)])),
        (typeof(With), Both, () => new Select(Names, new TableRef("w"), With: new With([new CommonTable("w", Stored)]))),
        (typeof(CommonTable), Both, () => new Select(Names, new TableRef("w"), With: new With([new CommonTable("w", Stored)]))),
        (typeof(UnionAll), Both, () => new Select(Names, new TableRef("w"),
            With: new With([new CommonTable("w", new UnionAll(Stored, Stored))], true))),
        (typeof(SoftTrashBranch), Both, () => Trash()),
        (typeof(SoftTrashUnion), Both, () => new SoftTrashUnion([Trash()], new Param(0, 1, "lim"), new Param(1, 0, "off"))),
        (typeof(CreateView), Both, () => new CreateView("census_view", Stored)),
    ];

    private static readonly (Type Type, string[] Providers, Func<Node> Sample)[] Changes =
    [
        (typeof(TableRef), Both, () => Versioned),
        (typeof(Update), Both, () => new Update(Versioned, [Rename])),
        (typeof(Delete), Both, () => new Delete(Versioned)),
        (typeof(Conflict), Both, () => Upsert),
        (typeof(ConflictUpdate), Both, () => Upsert),
        (typeof(UpdateData), Both, () => new UpdateData(Orm, [Rename], Always)),
        (typeof(DeleteData), Both, () => new DeleteData(Orm, "id", [new IntLit(1)])),
        (typeof(DeleteDataWhere), Both, () => new DeleteDataWhere(Orm, Always)),
        (typeof(SqliteCopyRows), Lite, () => new SqliteCopyRows(Orm, "scope_plain", Names)),
        (typeof(SqliteCopyRows), Lite, () => new SqliteCopyRows("scope_plain", Orm, Names)),
        (typeof(PgQuery), Pg, () => new PgQuery([new IntLit(1)], Versioned)),
        (typeof(PgExists), Pg, () => new PgExists(false, new PgQuery([new IntLit(1)], Versioned))),
        (typeof(PgScalar), Pg, () => new PgScalar(new PgQuery([new IntLit(1)], Versioned))),
        (typeof(PgRelation), Pg, () => new PgQuery([new IntLit(1)], new PgRelation(Orm))),
    ];

    private static readonly (Type Type, Func<Node> FirstVersion, Func<Node> Forged)[] Inserts =
    [
        (typeof(Insert),
            () => new Insert(Versioned, [new ColumnRef("id")], [new ValuesRow([new IntLit(1)])]),
            () => new Insert(Versioned, [new ColumnRef("id"), new ColumnRef("_VER")], [new ValuesRow([new IntLit(1), new IntLit(9)])])),
        (typeof(InsertData),
            () => new InsertData(Orm, [new ColumnRef("id")], [new DataRow([new IntLit(1)])]),
            () => new InsertData(Orm, [new ColumnRef("id"), new ColumnRef("_cur")], [new DataRow([new IntLit(1), new NullLit()])])),
        (typeof(InsertSelect),
            () => new InsertSelect(Orm, Names, new Select(Names, new TableRef("scope_plain"))),
            () => new InsertSelect(Orm, [new ColumnRef("name"), new ColumnRef("_at")],
                new Select([new ColumnRef("name"), new ClockNow()], new TableRef("scope_plain")))),
    ];

    private static readonly Type[] SchemaAsStored =
    [
        typeof(CreateTable), typeof(DropTable), typeof(AddColumn), typeof(DropColumn), typeof(RenameColumn), typeof(RenameTable),
        typeof(CreateIndex), typeof(DropIndex), typeof(CreateSequence), typeof(DropSequence), typeof(DropView),
        typeof(AddForeignKey), typeof(DropForeignKey), typeof(DropConstraint), typeof(AddConstraint), typeof(AlterColumn),
        typeof(UniqueDef), typeof(CheckDef), typeof(ForeignKeyDef), typeof(TablePrimaryKey), typeof(ColumnDef), typeof(TypeRef),
        typeof(ConvertForeignKeyAction), typeof(ConvertToLiveOnlyIndex), typeof(SoftDeleteColumn), typeof(SetComment),
        typeof(DropTrigger), typeof(DropFunction), typeof(SessionLock), typeof(ReconcileIndex), typeof(ReconcileIndexes),
        typeof(SqlitePragma), typeof(SqliteCreateTableFrom), typeof(SqliteRenameTable), typeof(SqliteDropObject),
        typeof(SqliteDuplicateKeys), typeof(PgComment), typeof(PgCreateTrigger), typeof(PgPlainIndex),
        typeof(PgReplaceConstraint),
    ];

    private static readonly Type[] CarriersJudgedByWhatTheyWrite =
    [
        typeof(Script), typeof(PgBlock), typeof(PgIf), typeof(PgPerform), typeof(PgRaise), typeof(PgExecuteFormat),
        typeof(PgExecuteStatement), typeof(PgDeclare), typeof(PgSetLocal),
    ];

    private static readonly Type[] TextOfTheCaller = [typeof(RawSql), typeof(BareLit), typeof(SqliteStored), typeof(PgDataLiteral), typeof(PgName)];

    private static readonly Type[] NoTable =
    [
        typeof(ColumnRef), typeof(And), typeof(Or), typeof(Not), typeof(Group), typeof(Compare), typeof(IsNull), typeof(IsNotNull),
        typeof(InList), typeof(Like), typeof(ILike), typeof(Call), typeof(Aggregate), typeof(CountFiltered), typeof(Cast),
        typeof(CaseWhen), typeof(Aliased), typeof(OrderTerm), typeof(OrderBy), typeof(Where), typeof(Limit), typeof(Offset),
        typeof(Assignment), typeof(ValuesRow), typeof(Returning), typeof(Plus), typeof(Coalesce), typeof(Star), typeof(NullLit),
        typeof(ClockNow), typeof(BoolLit), typeof(IntLit), typeof(DecimalLit), typeof(StringLit), typeof(AliasRef), typeof(Param),
        typeof(NamedParam), typeof(RowLock), typeof(AnyOf), typeof(NullSafeEquals), typeof(Comparable), typeof(JsonKeyText),
        typeof(JsonKeyExists), typeof(JsonArrayContainsString), typeof(JsonArrayContainsAny), typeof(OptionRank),
        typeof(MovedNumberOrEpochMillis), typeof(CustomFieldRead), typeof(CustomFieldOperand), typeof(ClockPlusMinutes),
        typeof(NamedLock), typeof(JsonDocumentOrEmpty), typeof(JsonConcat), typeof(JsonRemoveKey), typeof(JsonObjectOf),
        typeof(JsonIntOrZero), typeof(DataRow), typeof(NewUuid), typeof(ExistingTablesQuery), typeof(ConstraintColumnsOf),
        typeof(PgCall), typeof(PgCast), typeof(PgNullable), typeof(PgNegate), typeof(PgAll), typeof(PgAnyArray),
    ];

    private static SoftTrashBranch Trash() => new(
        "scope_versioned", Orm, "id", null, "deleted_at", null, new Where([new IsNotNull(new ColumnRef("deleted_at"))]));

    private static List<Type> Classified() =>
    [
        .. Reads.Select(r => r.Type).Distinct(), .. Changes.Select(c => c.Type).Distinct(), .. Inserts.Select(i => i.Type),
        .. SchemaAsStored, .. CarriersJudgedByWhatTheyWrite, .. TextOfTheCaller, .. NoTable,
    ];

    private static List<Type> Declared() =>
        new[] { typeof(Node).Assembly, typeof(SqliteProvider).Assembly, typeof(PostgresProvider).Assembly, typeof(Sql.StandardSerializer).Assembly }
            .SelectMany(a => a.GetTypes()).Where(t => !t.IsAbstract && typeof(Node).IsAssignableFrom(t)).ToList();

    [Fact(DisplayName = "AC-39 every node type of the library is classified by what it may do to an Orm table, so a new one fails here")]
    public void Every_node_type_is_classified()
    {
        var classified = Classified();

        Assert.Empty(Declared().Except(classified).Select(t => t.Name));
        Assert.Empty(classified.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key.Name));
    }

    [Fact(DisplayName = "AC-39 a node type that names a table is not classified as one that touches none")]
    public void A_node_that_names_a_table_is_not_tableless()
    {
        string[] naming = ["Table", "From", "Into", "To", "Relation"];

        var named = NoTable.Where(type => type.GetProperties().Any(p =>
            p.PropertyType == typeof(TableRef) || (p.PropertyType == typeof(string) && naming.Contains(p.Name))));

        Assert.Empty(named.Select(t => t.Name));
    }

    [Fact(DisplayName = "AC-34 every node that reads an Orm table is written with the current-version term")]
    public void Every_read_is_scoped()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        foreach (var (type, providers, sample) in Reads)
            foreach (var provider in providers)
            {
                var text = sample() is CreateView view
                    ? ViewDefinitions.Text(ScopeModel.Provider(provider), view)
                    : ScopeModel.Compile(provider, sample(), QueryScope.None).Text;

                Assert.True(text.Contains("\"_cur\" = 1", StringComparison.Ordinal), provider + " " + type.Name + ": " + text);
            }
    }

    [Fact(DisplayName = "AC-39 every node that would change an Orm table in place is refused by name")]
    public void Every_change_is_refused()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        foreach (var (type, providers, sample) in Changes)
            foreach (var provider in providers)
            {
                var refused = Record.Exception(() => ScopeModel.Compile(provider, sample(), QueryScope.None, StatementKind.Write));

                Assert.True(refused is RowHistoryModeException { Table: Orm }, provider + " " + type.Name + ": " + refused?.Message);
            }
    }

    [Fact(DisplayName = "AC-39 an insert writes a first version, and one that names a hidden version column is refused")]
    public void An_insert_writes_a_first_version_only()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        foreach (var (type, first, forged) in Inserts)
            foreach (var provider in Both)
            {
                Assert.Contains(Orm, ScopeModel.Compile(provider, first(), QueryScope.None, StatementKind.Write).Text, StringComparison.Ordinal);
                var refused = Record.Exception(() => ScopeModel.Compile(provider, forged(), QueryScope.None, StatementKind.Write));
                Assert.True(refused is RowHistoryModeException { Table: Orm }, provider + " " + type.Name + ": " + refused?.Message);
            }
    }
}
