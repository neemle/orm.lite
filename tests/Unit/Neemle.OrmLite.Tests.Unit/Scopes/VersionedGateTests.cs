using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Scopes;

public sealed record GateRow(long Id, string Name, DateTime? DeletedAt);

public sealed record GateStranger(long Id, string Name);

public sealed record GateTwin(long Id, string Name, DateTime? DeletedAt);

public sealed record GatePartial(long Id, DateTime? DeletedAt);

public sealed record GateOff(long Id, string Name, DateTime? DeletedAt);

public sealed record GateFirst(long Id, string Name);

public sealed record GateLate(long Id, string Name, DateTime? DeletedAt);

public sealed record GateWindow(long Id, string Name);

public sealed class VersionedGateTests
{
    private static EntityDescriptor Soft(Type type, string table, RowHistoryMode mode, params string[] columns)
    {
        var descriptor = EntityDescriptor.Of(type.FullName!, table, true).Property("Id", "id", ColumnType.Int64, false, true);
        foreach (var column in columns) descriptor = descriptor.Property(column, column, ColumnType.Text, false, false);
        return descriptor.Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", table).History(mode);
    }

    private static readonly Func<string, string> Lower = static property => property.ToLowerInvariant();

    [Fact(DisplayName = "AC-39 a second type on an Orm table is refused at registration unless it keeps the same columns in mode Orm")]
    public void A_second_type_on_an_Orm_table_is_refused()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        OrmMeta.Register<GateRow>(Soft(typeof(GateRow), "gate_rows", RowHistoryMode.Orm, "name"));

        var plain = Assert.Throws<RowHistoryModeException>(
            () => OrmMeta.Register<GateStranger>("gate_rows", Lower, ["id", "name"]));
        var folded = Assert.Throws<RowHistoryModeException>(
            () => OrmMeta.Register<GateStranger>("GATE_ROWS", Lower, ["id", "name"]));
        var off = Assert.Throws<RowHistoryModeException>(
            () => OrmMeta.Register<GateOff>(Soft(typeof(GateOff), "gate_rows", RowHistoryMode.Off, "name")));
        var partial = Assert.Throws<RowHistoryModeException>(
            () => OrmMeta.Register<GatePartial>(Soft(typeof(GatePartial), "gate_rows", RowHistoryMode.Orm)));
        OrmMeta.Register<GateTwin>(Soft(typeof(GateTwin), "gate_rows", RowHistoryMode.Orm, "name"));

        Assert.All(new[] { plain, off, partial }, refusal => Assert.Equal("gate_rows", refusal.Table));
        Assert.Equal("GATE_ROWS", folded.Table);
        Assert.Contains(typeof(GateStranger).FullName!, plain.Message, StringComparison.Ordinal);
        Assert.False(OrmMeta.TryGetSoftDelete(typeof(GateStranger), out _));
        Assert.Throws<InvalidOperationException>(() => OrmMeta.Get(typeof(GateStranger)));
        Assert.Contains("\"_cur\" = 1", ScopeModel.Compile(nameof(SqliteProvider), Read("gate_rows"), QueryScope.None).Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC-39 an Orm type on a table that another type already maps without versions is refused at registration")]
    public void An_Orm_type_over_a_plain_one_is_refused()
    {
        OrmMeta.Register<GateFirst>("gate_late", Lower, ["id", "name"]);

        var refusal = Assert.Throws<RowHistoryModeException>(
            () => OrmMeta.Register<GateLate>(Soft(typeof(GateLate), "gate_late", RowHistoryMode.Orm, "name")));

        Assert.Equal("gate_late", refusal.Table);
    }

    [Theory(DisplayName = "AC-34 the facts a caller puts on a table reference cannot lift the current-version term")]
    [MemberData(nameof(Providers))]
    public void Facts_cannot_unscope(string provider)
    {
        var tree = new Select([new IntLit(1)], new TableRef("scope_versioned") { Facts = new TableFacts(null, false) });

        Assert.Contains("\"_cur\" = 1", ScopeModel.Compile(provider, tree, QueryScope.None).Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC-39 a node that hides its children is judged by what it writes, not by what it lists")]
    [MemberData(nameof(Providers))]
    public void A_disguised_write_is_refused(string provider)
    {
        var disguised = new Disguised(new Delete(new TableRef("scope_versioned")));
        var bolted = new Disguised(
            new Insert(new TableRef("scope_versioned"), [new ColumnRef("id")], [new ValuesRow([new IntLit(1)])]),
            new ConflictUpdate([new Assignment(new ColumnRef("name"), new StringLit("x"))]));

        Assert.Throws<RowHistoryModeException>(() => ScopeModel.Compile(provider, disguised, QueryScope.None, StatementKind.Write));
        Assert.Throws<RowHistoryModeException>(() => ScopeModel.Compile(provider, bolted, QueryScope.None, StatementKind.Write));
    }

    [Fact(DisplayName = "AC-39 a provider whose serializer cannot add the terms is refused for an Orm table and runs a plain one")]
    public void A_serializer_without_the_pass_is_refused()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var provider = new Unscoping();

        var read = Assert.Throws<RowHistoryModeException>(
            () => StatementCompiler.Compile(Read("scope_versioned"), provider, StatementKind.Read));
        Assert.Throws<RowHistoryModeException>(() => StatementCompiler.Compile(
            new UpdateData("scope_versioned", [new Assignment(new ColumnRef("name"), new StringLit("x"))],
                new Compare(CompareOp.Equal, new IntLit(1), new IntLit(1))), provider, StatementKind.Write));

        Assert.Equal("scope_versioned", read.Table);
        Assert.Equal("text", StatementCompiler.Compile(Read("scope_plain"), provider, StatementKind.Read).Text);
    }

    [Theory(DisplayName = "AC-37 a serializer called without the library's pass refuses an Orm table by name and writes a plain one")]
    [MemberData(nameof(Providers))]
    public void An_unscoped_serializer_refuses_an_Orm_table(string provider)
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var target = ScopeModel.Provider(provider);
        Node[] named =
        [
            Read("scope_versioned"),
            new Update(new TableRef("scope_versioned"), [new Assignment(new ColumnRef("name"), new StringLit("x"))]),
            new DeleteDataWhere("scope_versioned", new Compare(CompareOp.Equal, new IntLit(1), new IntLit(1))),
            new CreateView("gate_unscoped", Read("scope_versioned")),
        ];

        foreach (var tree in named)
            Assert.Equal("scope_versioned",
                Assert.Throws<RowHistoryModeException>(() => target.CreateSerializer().Serialize(tree)).Table);
        Assert.Equal("SELECT 1 FROM \"scope_soft\"", target.CreateSerializer().Serialize(Read("scope_soft")).Text);
    }

    [Fact(DisplayName = "AC-37 a PostgreSQL view that names an Orm table through a provider node is refused by name")]
    public void A_view_over_a_provider_node_is_refused()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var postgres = ScopeModel.Provider(nameof(Postgres.PostgresProvider));
        CreateView Over(Node from) => new("gate_window", new Select(
            [new ColumnRef("id")], new TableRef("scope_plain"),
            new Where([new Postgres.PgExists(false, new Postgres.PgQuery([new IntLit(1)], from))])));

        foreach (Node from in new Node[] { new Postgres.PgRelation("scope_versioned"), new TableRef("scope_versioned") })
        {
            Assert.Equal("scope_versioned",
                Assert.Throws<RowHistoryModeException>(() => ViewDefinitions.Text(postgres, Over(from))).Table);
            Assert.Throws<RowHistoryModeException>(() => DdlCompiler.Render([Over(from)], postgres));
        }
        Assert.Contains("scope_plain", ViewDefinitions.Text(postgres, Over(new Postgres.PgRelation("scope_plain"))), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC-35 a projection that would return a hidden version column is refused by name")]
    [MemberData(nameof(Providers))]
    public void Hidden_columns_are_not_projected(string provider)
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var on = new Compare(CompareOp.Equal, new IntLit(1), new IntLit(1));
        var versioned = new TableRef("scope_versioned", "v");
        Node[] exposing =
        [
            new Select([new Star()], new TableRef("scope_versioned")),
            new Select([new Star("v")], versioned),
            new Select([new Star()], new TableRef("scope_plain", "p"), Joins: [new InnerJoin(versioned, on)]),
            new Select([new Star("v")], new TableRef("scope_plain", "p"), Joins: [new LeftJoin(versioned, on)]),
            new Select([new Call(Fn.Coalesce, [new Star("v"), new IntLit(0)])], versioned),
            new Select([new ColumnRef("_ver")], new TableRef("scope_versioned")),
            new Select([new Aliased(new ColumnRef("_AT", new AliasRef("v")), "at")], versioned),
            new Select([new ColumnRef("id")], new TableRef("scope_plain"),
                new Where([new InSubquery(new ColumnRef("id"), new Select([new ColumnRef("_tx")], new TableRef("scope_versioned")))])),
        ];

        foreach (var tree in exposing)
            Assert.Equal("scope_versioned", Assert.Throws<RowHistoryModeException>(
                () => ScopeModel.Compile(provider, tree, QueryScope.IncludeVersions)).Table);
        Assert.Equal("scope_versioned", Assert.Throws<RowHistoryModeException>(() => ScopeModel.Compile(provider,
            new Insert(new TableRef("scope_versioned"), [new ColumnRef("id")], [new ValuesRow([new IntLit(1)])],
                Returning: new Returning([new Star()])), QueryScope.None, StatementKind.Write)).Table);

        ScopeModel.Compile(provider, new Select([new Call(Fn.Count, [new Star()])], new TableRef("scope_versioned")), QueryScope.None);
        ScopeModel.Compile(provider, new Select([new Star("p")], new TableRef("scope_plain", "p"), Joins: [new InnerJoin(versioned, on)]), QueryScope.None);
        ScopeModel.Compile(provider, new Select([new Star(), new ColumnRef("_at")], new TableRef("scope_soft")), QueryScope.None);
    }

    [Fact(DisplayName = "AC-34 PostgreSQL folds a bare name, so a bare name in another letter case is the Orm table and a quoted one is not")]
    public void A_bare_name_is_folded_on_PostgreSQL()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var postgres = nameof(Postgres.PostgresProvider);

        var bare = ScopeModel.Compile(postgres, new Select([new IntLit(1)], new TableRef("SCOPE_Versioned", Bare: true)), QueryScope.None).Text;
        var quoted = ScopeModel.Compile(postgres, Read("SCOPE_Versioned"), QueryScope.None).Text;

        Assert.Equal("SELECT 1 FROM SCOPE_Versioned WHERE \"_cur\" = 1", bare);
        Assert.Equal("SELECT 1 FROM \"SCOPE_Versioned\"", quoted);
    }

    private static string Exists(string text)
    {
        var start = text.IndexOf("EXISTS (", StringComparison.Ordinal);
        var depth = 0;
        for (var i = start + "EXISTS ".Length; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')' && --depth == 0) return text[start..(i + 1)];
        }
        return "";
    }

    [Theory(DisplayName = "AC-36 a subquery in an assigned value runs as the compiled update shows it, current rows only")]
    [MemberData(nameof(Providers))]
    public void An_assigned_subquery_runs_as_rendered(string provider)
    {
        foreach (var deleted in new[] { false, true })
        {
            var query = ScopeModel.Query<ScopeVersioned>(provider).Where(r => r.Id == 1L)
                .SetPredicate(r => r.Name, r => Db.Exists<ScopeNode>(n => n.Id == 2L));
            if (deleted) query.IncludingDeleted();

            var update = query.CompileUpdate();
            var insert = update.Versioned!.Then([[1L, 1L]])[1].Statement.Text;

            Assert.Contains("\"_cur\" = 1", Exists(update.Text), StringComparison.Ordinal);
            Assert.Equal(Exists(update.Text), Exists(insert));
            Assert.DoesNotContain("\"_cur\" = 1", insert.Replace(Exists(insert), "", StringComparison.Ordinal), StringComparison.Ordinal);
        }
    }

    [Theory(DisplayName = "AC-36 an assigned value that reads the written table or a view is refused by name, because the flip comes first")]
    [MemberData(nameof(Providers))]
    public void An_assigned_value_that_reads_after_the_flip_is_refused(string provider)
    {
        OrmMeta.Register<GateWindow>(EntityDescriptor.Of(typeof(GateWindow).FullName!, "gate_window_view", false)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .View());
        var self = ScopeModel.Query<ScopeVersioned>(provider).Where(r => r.Id == 1L)
            .SetPredicate(r => r.Name, r => Db.Exists<ScopeVersioned>(o => o.Id == 2L));
        var view = ScopeModel.Query<ScopeVersioned>(provider).Where(r => r.Id == 1L)
            .SetPredicate(r => r.Name, r => Db.Exists<GateWindow>(o => o.Id == 2L));

        Assert.Equal("scope_versioned", Assert.Throws<RowHistoryModeException>(() => self.CompileUpdate()).Table);
        Assert.Equal("scope_versioned", Assert.Throws<RowHistoryModeException>(() => view.CompileUpdate()).Table);
        ScopeModel.Query<ScopeVersioned>(provider).Where(r => Db.Exists<ScopeVersioned>(o => o.Id == 2L))
            .Set(r => r.Name, "x").CompileUpdate();
    }

    public static IEnumerable<object[]> Providers() => ScopeModel.Providers();

    private static Select Read(string table) => new([new IntLit(1)], new TableRef(table));

    private sealed record Disguised(params Node[] Written) : Node
    {
        public override IReadOnlyList<Node> Children() => [];

        public override void Accept(INodeVisitor visitor)
        {
            foreach (var node in Written) node.Accept(visitor);
        }
    }

    private sealed class Unwritten : ISerializer
    {
        public SerializedStatement Serialize(Node root) => new("text", []);

        public string Fragment(Node node) => "text";
    }

    private sealed class Unscoping : ISqlProvider
    {
        public string Id => "unscoping";

        public CapabilitySet Capabilities => TestCapabilities.All(Support.Native);

        public ISerializer CreateSerializer() => new Unwritten();
    }
}
