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
