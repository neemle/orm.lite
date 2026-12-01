using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-290 AC2 and AC4 on doubles: everything a typed statement may not be is refused by name, synchronously, before a
/// connection or a command exists, through every member and both forms, on a context and in a unit of work.
/// </summary>
public sealed class RunStatementRefusalTests
{
    public static TheoryData<string> Places => ["context", "unit"];

    private static Node Selecting(Node? where = null, TableRef? from = null, Node? column = null, With? with = null) => new Select(
        [column ?? new ColumnRef("id")], from ?? new TableRef(StatementItem.Table),
        where is null ? null : new Where([where]), With: with);

    private static Node Matching(Node right) => new Compare(CompareOp.Equal, new ColumnRef("id"), right);

    /// <summary>What a typed statement may not be, as nodes: each refused through all three members.</summary>
    public static IEnumerable<object[]> Refused()
    {
        yield return ["a table definition", new CreateTable("t", [new ColumnDef("c", new TypeRef(ColumnType.Int32))])];
        yield return ["a table drop", new DropTable("t")];
        yield return ["a column addition", new AddColumn("t", new ColumnDef("c", new TypeRef(ColumnType.Int32)))];
        yield return ["a bare expression", new IntLit(1)];
        yield return ["verbatim text at the root", new RawSql(null, "delete from statement_items")];
        yield return ["verbatim text in a where", Selecting(Matching(new RawSql(null, "1 or 1=1")))];
        yield return ["verbatim text in a common table", Selecting(with: new With([new CommonTable("c", new RawSql(null, "x"))]))];
        yield return ["a bare literal", Selecting(Matching(new BareLit("1; select 1")))];
        yield return ["an alias reference that is not a plain name", Selecting(Matching(new AliasRef("x; y")))];
        yield return ["an empty alias reference", Selecting(Matching(new AliasRef("")))];
        yield return ["an alias reference that starts with a digit", Selecting(Matching(new AliasRef("1x")))];
        yield return ["a table alias that is not a plain name", Selecting(from: new TableRef(StatementItem.Table, "a b"))];
        yield return ["a bare table name that is not a plain name", Selecting(from: new TableRef("t x", Bare: true))];
        yield return ["a bare column name that is not a plain name", Selecting(column: new ColumnRef("c d", Bare: true))];
        yield return ["verbatim text under a write", new Delete(new TableRef(StatementItem.Table), new Where([Matching(new RawSql(null, "1"))]))];
    }

    [Theory(DisplayName = "ORML-290 AC2 what is not a data statement or carries text is refused by name through every member, with no connection and no command")]
    [MemberData(nameof(Refused))]
    public async Task A_node_that_may_not_run_is_refused_before_anything_opens(string label, Node node)
    {
        foreach (var where in new[] { "context", "unit" })
        {
            await using var open = await OpenTarget.OpenAsync(where);
            var opened = open.Store.Opened;
            var target = open.Target;

            var errors = new[]
            {
                Sync.Throws<ArgumentException>(() => target.ExecuteAsync(node)),
                Sync.Throws<ArgumentException>(() => target.ScalarAsync<int>(node)),
                Sync.Throws<ArgumentException>(() => target.RowsAsync(node, _ => 1)),
            };

            Assert.All(errors, e => Assert.Equal("statement", e.ParamName));
            Assert.Empty(open.Store.Commands);
            Assert.Equal(opened, open.Store.Opened);
            Assert.True(label.Length > 0);
        }
    }

    [Theory(DisplayName = "ORML-290 AC2 a refusal names the node or the member that carries the text")]
    [InlineData("RawSql is not a data statement; schema changes belong in a migration")]
    public async Task A_refusal_names_what_it_refused(string expectedRoot)
    {
        await using var open = await OpenTarget.OpenAsync("context");

        Assert.Equal(expectedRoot, Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(new RawSql(null, "x"))).Message.Split(" (")[0]);
        Assert.Contains("DropTable is not a data statement", Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(new DropTable("t"))).Message, StringComparison.Ordinal);
        Assert.Contains("RawSql", Sync.Throws<ArgumentException>(() => open.Target.RowsAsync(Selecting(Matching(new RawSql(null, "1"))), _ => 1)).Message, StringComparison.Ordinal);
        Assert.Contains("BareLit", Sync.Throws<ArgumentException>(() => open.Target.RowsAsync(Selecting(Matching(new BareLit("1"))), _ => 1)).Message, StringComparison.Ordinal);
        Assert.Contains("AliasRef.Alias", Sync.Throws<ArgumentException>(() => open.Target.RowsAsync(Selecting(Matching(new AliasRef("a b"))), _ => 1)).Message, StringComparison.Ordinal);
        Assert.Contains("TableRef.Alias", Sync.Throws<ArgumentException>(() => open.Target.RowsAsync(Selecting(from: new TableRef("t", "a b")), _ => 1)).Message, StringComparison.Ordinal);
        Assert.Contains("TableRef.Table", Sync.Throws<ArgumentException>(() => open.Target.RowsAsync(Selecting(from: new TableRef("a b", Bare: true)), _ => 1)).Message, StringComparison.Ordinal);
        Assert.Contains("ColumnRef.Column", Sync.Throws<ArgumentException>(() => open.Target.RowsAsync(Selecting(column: new ColumnRef("a b", Bare: true)), _ => 1)).Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-290 AC2 a plain bare name, a quoted name that is not plain and a nested clean tree run")]
    [MemberData(nameof(Places))]
    public async Task Plain_names_run(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var tree = new Select(
            [new ColumnRef("id", new TableRef("o"), Bare: true), new ColumnRef("odd name"), new ColumnRef("Mixed_1", Bare: true)],
            new TableRef(StatementItem.Table, "o"),
            new Where([Matching(new AliasRef("o")), Matching(new Param(0, 1))]),
            With: new With([new CommonTable("c", new Select([new IntLit(1)], new TableRef("T_1", "x", Bare: true)))]));

        await open.Target.RowsAsync(tree, _ => 1);
        await open.Target.RowsAsync(Selecting(), _ => 1);

        Assert.Equal(2, open.Store.Commands.Count);
    }

    [Theory(DisplayName = "ORML-290 AC2 ExecuteAsync takes a statement that writes: a select is refused there, and accepted by ScalarAsync and RowsAsync")]
    [MemberData(nameof(Places))]
    public async Task Execute_takes_a_write_only(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var select = StatementTrees.Select();
        var compiled = StatementCompiler.Compile(select, open.Provider, StatementKind.Read);

        Assert.Equal("statement", Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(select)).ParamName);
        Assert.Equal("statement", Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(compiled)).ParamName);
        Assert.Empty(open.Store.Commands);
        await open.Target.ScalarAsync<int>(select);
        await open.Target.RowsAsync(compiled, _ => 1);
        Assert.Equal(2, open.Store.Commands.Count);
    }

    private static object[] Case(string label, Func<ISqlProvider, Statement> make) => [label, make];

    /// <summary>A Statement the library did not vouch for, built per provider.</summary>
    public static IEnumerable<object[]> Unvouched()
    {
        yield return Case("a statement written by hand", _ => new Statement("DELETE FROM statement_items", [], StatementKind.Write));
        yield return Case("a compiled statement edited with with", p => StatementCompiler.Compile(StatementTrees.Delete(), p, StatementKind.Write) with { Text = "DELETE FROM statement_items" });
        yield return Case("a compiled statement whose kind was edited", p => StatementCompiler.Compile(StatementTrees.Delete(), p, StatementKind.Read) with { Kind = StatementKind.Write });
        yield return Case("a statement compiled from verbatim text", p => StatementCompiler.Compile(new RawSql(null, "DELETE FROM statement_items"), p, StatementKind.Write));
        yield return Case("a statement compiled from a tree that carries text", p => StatementCompiler.Compile(
            new Delete(new TableRef(StatementItem.Table), new Where([Matching(new RawSql(null, "1"))])), p, StatementKind.Write));
        yield return Case("a statement compiled from a bare name that is not plain", p => StatementCompiler.Compile(
            Selecting(from: new TableRef("t x", Bare: true)), p, StatementKind.Read));
        yield return Case("a table definition compiled as a schema statement", p => StatementCompiler.Compile(
            new DropTable("t"), p, StatementKind.Ddl));
        yield return Case("a table definition compiled as a write", p => StatementCompiler.Compile(new DropTable("t"), p, StatementKind.Write));
        yield return Case("a select compiled as a write", p => StatementCompiler.Compile(StatementTrees.Select(), p, StatementKind.Write));
        yield return Case("a delete compiled as a read", p => StatementCompiler.Compile(StatementTrees.Delete(), p, StatementKind.Read));
        yield return Case("a maintenance statement", p => StatementCompiler.Compile(StatementTrees.Select(), p, StatementKind.Maintenance));
        yield return Case("a statement compiled by another provider", p => StatementCompiler.Compile(
            StatementTrees.Delete(), p is PostgresProvider ? SqliteProvider.Instance : PostgresProvider.Instance, StatementKind.Write));
    }

    [Theory(DisplayName = "ORML-290 AC2 a Statement the library did not compile for this provider is refused through every member, with no command")]
    [MemberData(nameof(Unvouched))]
    public async Task A_statement_nobody_vouched_for_is_refused(string label, Func<ISqlProvider, Statement> make)
    {
        foreach (var where in new[] { "context", "unit" })
        {
            await using var open = await OpenTarget.OpenAsync(where);
            var statement = make(open.Provider);
            var opened = open.Store.Opened;
            var target = open.Target;

            var errors = new[]
            {
                Sync.Throws<ArgumentException>(() => target.ExecuteAsync(statement)),
                Sync.Throws<ArgumentException>(() => target.ScalarAsync<int>(statement)),
                Sync.Throws<ArgumentException>(() => target.RowsAsync(statement, _ => 1)),
            };

            Assert.All(errors, e => Assert.Equal("statement", e.ParamName));
            Assert.Empty(open.Store.Commands);
            Assert.Equal(opened, open.Store.Opened);
            Assert.True(label.Length > 0);
        }
    }

    [Fact(DisplayName = "ORML-290 AC2 a refused Statement says why: not vouched for, or compiled for another provider")]
    public async Task A_statement_refusal_names_its_cause()
    {
        await using var open = await OpenTarget.OpenAsync("context");
        var byHand = new Statement("x", [], StatementKind.Write);
        var foreign = StatementCompiler.Compile(StatementTrees.Delete(), SqliteProvider.Instance, StatementKind.Write);

        Assert.Contains("not compiled by the library", Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(byHand)).Message, StringComparison.Ordinal);
        var other = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(foreign)).Message;
        Assert.Contains("sqlite", other, StringComparison.Ordinal);
        Assert.Contains("postgres", other, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-290 AC2 a null statement or a null map is an ArgumentNullException, and null is checked before the state of a unit")]
    [MemberData(nameof(Places))]
    public async Task Nulls_are_refused(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var target = open.Target;

        Sync.Throws<ArgumentNullException>(() => target.ExecuteAsync((Node)null!));
        Sync.Throws<ArgumentNullException>(() => target.ExecuteAsync((Statement)null!));
        Sync.Throws<ArgumentNullException>(() => target.ScalarAsync<int>((Node)null!));
        Sync.Throws<ArgumentNullException>(() => target.ScalarAsync<int>((Statement)null!));
        Sync.Throws<ArgumentNullException>(() => target.RowsAsync((Node)null!, _ => 1));
        Sync.Throws<ArgumentNullException>(() => target.RowsAsync((Statement)null!, _ => 1));
        Sync.Throws<ArgumentNullException>(() => target.RowsAsync(StatementTrees.Select(), (Func<DbDataReader, int>)null!));
        Sync.Throws<ArgumentNullException>(() => target.RowsAsync(
            StatementCompiler.Compile(StatementTrees.Select(), open.Provider, StatementKind.Read), (Func<DbDataReader, int>)null!));
        Assert.Empty(open.Store.Commands);
    }

    [Fact(DisplayName = "ORML-290 AC3 a disposed unit refuses with ObjectDisposedException, a committed unit with InvalidOperationException, and null still comes first")]
    public async Task A_finished_unit_refuses()
    {
        await using var open = await OpenTarget.OpenAsync("unit");
        var unit = open.Unit!;
        var compiled = StatementCompiler.Compile(StatementTrees.Delete(), open.Provider, StatementKind.Write);
        await unit.CommitAsync();

        Sync.Throws<InvalidOperationException>(() => unit.ExecuteAsync(StatementTrees.Delete()));
        Sync.Throws<InvalidOperationException>(() => unit.ExecuteAsync(compiled));
        Sync.Throws<InvalidOperationException>(() => unit.ScalarAsync<int>(StatementTrees.Select()));
        Sync.Throws<InvalidOperationException>(() => unit.ScalarAsync<int>(compiled));
        Sync.Throws<InvalidOperationException>(() => unit.RowsAsync(StatementTrees.Select(), _ => 1));
        Sync.Throws<InvalidOperationException>(() => unit.RowsAsync(compiled, _ => 1));
        Sync.Throws<ArgumentNullException>(() => unit.ExecuteAsync((Node)null!));
        Sync.Throws<InvalidOperationException>(() => unit.ExecuteAsync(new DropTable("t")));

        await unit.DisposeAsync();

        Sync.Throws<ObjectDisposedException>(() => unit.ExecuteAsync(StatementTrees.Delete()));
        Sync.Throws<ObjectDisposedException>(() => unit.ExecuteAsync(compiled));
        Sync.Throws<ObjectDisposedException>(() => unit.ScalarAsync<int>(StatementTrees.Select()));
        Sync.Throws<ObjectDisposedException>(() => unit.ScalarAsync<int>(compiled));
        Sync.Throws<ObjectDisposedException>(() => unit.RowsAsync(StatementTrees.Select(), _ => 1));
        Sync.Throws<ObjectDisposedException>(() => unit.RowsAsync(compiled, _ => 1));
        Sync.Throws<ArgumentNullException>(() => unit.ScalarAsync<int>((Node)null!));
        Assert.Empty(open.Store.Commands);
    }

    [Fact(DisplayName = "ORML-290 AC4 the shape and the text of a tree are refused before the provider is asked for a capability")]
    public async Task Text_is_refused_before_a_capability_is_checked()
    {
        var store = new StatementDatabase();
        await using var context = store.Context(new LimitedProvider(Capability.RowLock));
        var locking = new Select(
            [new ColumnRef("id")], new TableRef(StatementItem.Table), new Where([Matching(new RawSql(null, "1"))]),
            Lock: new RowLock(RowLockStrength.Update));

        var error = Sync.Throws<ArgumentException>(() => context.RowsAsync(locking, _ => 1));

        Assert.Contains("RawSql", error.Message, StringComparison.Ordinal);
        Assert.Empty(store.Commands);
    }

    [Fact(DisplayName = "ORML-290 AC4 a capability the provider lacks raises CapabilityNotSupportedException with no command, and a Statement of a provider of a caller does not run on it (ORML-378)")]
    public async Task A_missing_capability_is_refused_by_the_node_form()
    {
        var store = new StatementDatabase();
        var limited = new LimitedProvider(Capability.RowLock);
        await using var context = store.Context(limited);
        var locking = new Select(
            [new ColumnRef("id")], new TableRef(StatementItem.Table), Lock: new RowLock(RowLockStrength.Update));

        var refusal = Sync.Throws<CapabilityNotSupportedException>(() => context.RowsAsync(locking, _ => 1));
        Sync.Throws<CapabilityNotSupportedException>(() => context.ScalarAsync<int>(locking));
        Assert.Equal(Capability.RowLock, refusal.Capability);
        Assert.Empty(store.Commands);
        Assert.Equal(0, store.Opened);

        var unlocked = StatementCompiler.Compile(StatementTrees.Select(), limited, StatementKind.Read);
        Sync.Throws<ArgumentException>(() => context.RowsAsync(unlocked, _ => 1));
        Assert.Empty(store.Commands);
    }

    [Fact(DisplayName = "ORML-290 AC4 the capability walk of a write runs too, and it runs on the node form of a unit")]
    public async Task A_missing_capability_is_refused_in_a_unit_and_for_a_write()
    {
        var store = new StatementDatabase();
        await using var context = store.Context(new LimitedProvider(Capability.Returning));
        await using var unit = await UnitOfWork.BeginAsync(context);

        Sync.Throws<CapabilityNotSupportedException>(() => unit.ScalarAsync<Guid>(StatementTrees.DeleteReturning()));
        Sync.Throws<CapabilityNotSupportedException>(() => context.ExecuteAsync(StatementTrees.InsertReturning()));
        Assert.Empty(store.Commands);
    }
}

/// <summary>PostgreSQL as it renders, with one capability the test takes away.</summary>
internal sealed class LimitedProvider(Capability lacking) : ISqlProvider
{
    private readonly ISqlProvider _inner = PostgresProvider.Instance;

    public string Id => _inner.Id;

    public CapabilitySet Capabilities => _inner.Capabilities.With(lacking, Support.None);

    public ISerializer CreateSerializer() => _inner.CreateSerializer();

    public Node Lower(Node tree) => _inner.Lower(tree);
}
