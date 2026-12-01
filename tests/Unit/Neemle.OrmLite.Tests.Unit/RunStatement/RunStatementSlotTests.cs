using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-290 section 803 round 1 (L1, L2, L8) beyond the reviewer's own cases: a bare name that is a reserved word, the one
/// slot written as words side by side (Select.Joins), what a tree DOES wherever it stands (a data-modifying common table
/// under a Select makes a write), and a null where a node or a name is required, named by owner and member. Every
/// refusal is made by the call with no connection and no command, in a Node and in the Statement the compiler wrote.
/// </summary>
public sealed class RunStatementSlotTests
{
    private static readonly (string Where, ISqlProvider Provider)[] Sites =
    [
        ("context", PostgresProvider.Instance), ("unit", PostgresProvider.Instance), ("context", SqliteProvider.Instance),
    ];

    private static Select Selecting(Node column, NodeList? joins = null, TableRef? from = null) =>
        new([column], from ?? new TableRef(StatementItem.Table), Joins: joins);

    private static async Task AssertRefusedAsync(Node tree, string expected, bool compiles = true)
    {
        foreach (var (where, provider) in Sites)
        {
            await using var open = await OpenTarget.OpenAsync(where, provider);
            var opened = open.Store.Opened;
            var target = open.Target;

            var errors = new[]
            {
                Sync.Throws<ArgumentException>(() => target.ScalarAsync<int>(tree)),
                Sync.Throws<ArgumentException>(() => target.RowsAsync(tree, _ => 1)),
            };

            Assert.All(errors, e => Assert.Equal("statement", e.ParamName));
            Assert.All(errors, e => Assert.Contains(expected, e.Message, StringComparison.Ordinal));
            Assert.Empty(open.Store.Commands);
            Assert.Equal(opened, open.Store.Opened);

            if (!compiles) continue;
            var compiled = StatementCompiler.Compile(tree, provider, StatementKind.Read);
            Assert.Contains("not compiled by the library",
                Sync.Throws<ArgumentException>(() => target.ScalarAsync<int>(compiled)).Message, StringComparison.Ordinal);
            Assert.Empty(open.Store.Commands);
        }
    }

    public static TheoryData<string> Words => new() { "into", "INTO", "Select", "user", "current_user", "returning", "values", "for" };

    [Theory(DisplayName = "ORML-290 803 L1 a bare name that is a reserved word is refused whichever way it is spelled, in each slot that writes one bare")]
    [MemberData(nameof(Words))]
    public async Task A_reserved_word_is_not_a_bare_name(string word)
    {
        await AssertRefusedAsync(Selecting(new AliasRef(word)), "AliasRef.Alias is a reserved word");
        await AssertRefusedAsync(Selecting(new IntLit(1), from: new TableRef(StatementItem.Table, word)), "TableRef.Alias is a reserved word");
        await AssertRefusedAsync(Selecting(new IntLit(1), from: new TableRef(word, null, true)), "TableRef.Table is a reserved word");
        await AssertRefusedAsync(Selecting(new ColumnRef(word, null, true)), "ColumnRef.Column is a reserved word");
    }

    [Theory(DisplayName = "ORML-290 803 L1 a quoted name may be a reserved word: only the name written bare is refused")]
    [InlineData("order")]
    [InlineData("user")]
    public async Task A_quoted_name_may_be_a_reserved_word(string word)
    {
        foreach (var (where, provider) in Sites)
        {
            await using var open = await OpenTarget.OpenAsync(where, provider);

            await open.Target.ScalarAsync<int>(Selecting(new ColumnRef(word), from: new TableRef(word)));

            Assert.Single(open.Store.Commands);
        }
    }

    public static TheoryData<string> Slots => new() { "alias", "table", "column" };

    [Theory(DisplayName = "ORML-290 803 L1 the words of a statement cannot stand side by side in Select.Joins: only a join does")]
    [MemberData(nameof(Slots))]
    public async Task Select_Joins_holds_joins_only(string kind)
    {
        Node beside = kind switch
        {
            "alias" => new AliasRef("pg_advisory_lock"),
            "table" => new TableRef("made", null, true),
            _ => new ColumnRef("abs", null, true),
        };

        await AssertRefusedAsync(Selecting(new IntLit(1), [beside, new Group(new IntLit(290))]), "Select.Joins takes joins only, not " + beside.Name);
        await AssertRefusedAsync(Selecting(new IntLit(1), [new InnerJoin(new TableRef("o"), new BoolLit(true)), beside]), "Select.Joins takes joins only");
        await AssertRefusedAsync(Selecting(new IntLit(1), [null!]), "Select.Joins holds a null node", compiles: false);
    }

    [Fact(DisplayName = "ORML-290 803 L1 a join and a left join stand in Select.Joins (positive control)")]
    public async Task Joins_run()
    {
        var join = new Select([new IntLit(1)], new TableRef(StatementItem.Table),
            Joins: [new InnerJoin(new TableRef("o1", "j"), new BoolLit(true)), new LeftJoin(new TableRef("o2", "k"), new BoolLit(true))]);

        foreach (var (where, provider) in Sites)
        {
            await using var open = await OpenTarget.OpenAsync(where, provider);

            await open.Target.ScalarAsync<int>(join);
            await open.Target.ScalarAsync<int>(StatementCompiler.Compile(join, provider, StatementKind.Read));

            Assert.Equal(2, open.Store.Commands.Count);
        }
    }

    private static Select Cte(Node modifying) => new(
        [new Call(Fn.Count, [new Star()])], new TableRef("d"), With: new With([new CommonTable("d", modifying)]));

    private static Delete Deleting() => new(new TableRef(StatementItem.Table), Returning: new Returning([new ColumnRef("id")]));

    [Fact(DisplayName = "ORML-290 803 L2 a write anywhere in the tree makes the statement a write: it takes ExecuteAsync, and a compile asked for a read is not runnable")]
    public async Task A_data_modifying_common_table_writes()
    {
        foreach (var (where, provider) in Sites)
        {
            await using var open = await OpenTarget.OpenAsync(where, provider);
            var tree = Cte(Deleting());

            await open.Target.ExecuteAsync(tree);
            var asWrite = StatementCompiler.Compile(tree, provider, StatementKind.Write);
            await open.Target.ScalarAsync<int>(asWrite);

            Assert.Equal(StatementKind.Write, asWrite.Kind);
            Assert.Equal(2, open.Store.Commands.Count);
            var asRead = StatementCompiler.Compile(tree, provider, StatementKind.Read);
            Assert.Contains("not compiled by the library",
                Sync.Throws<ArgumentException>(() => open.Target.ScalarAsync<int>(asRead)).Message, StringComparison.Ordinal);
            Assert.Equal(2, open.Store.Commands.Count);
        }
    }

    [Fact(DisplayName = "ORML-290 803 L2 a select with no write in it is still a read, and ExecuteAsync refuses it")]
    public async Task A_read_stays_a_read()
    {
        await using var open = await OpenTarget.OpenAsync("context", PostgresProvider.Instance);
        var tree = Cte(new Select([new IntLit(1)]));

        Assert.Equal(StatementKind.Read, StatementCompiler.Compile(tree, PostgresProvider.Instance, StatementKind.Read).Kind);
        Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(tree));
        await open.Target.ScalarAsync<int>(tree);
    }

    public static TheoryData<string, string> Nulls => new()
    {
        { "alias", "AliasRef.Alias is null" },
        { "table", "TableRef.Table is null" },
        { "column", "ColumnRef.Column is null" },
        { "named", "NamedParam.Parameter is null" },
        { "table-alias-bare", "TableRef.Table is null" },
        { "group", "Group holds a null node (Group.Inner)" },
        { "list", "Select holds a null node (Select.Columns)" },
        { "and", "And holds a null node (And.Right)" },
    };

    [Theory(DisplayName = "ORML-290 803 L8 a null where a node or a name is required is a named refusal, not a NullReferenceException")]
    [MemberData(nameof(Nulls))]
    public async Task A_null_is_refused_by_name(string which, string expected)
    {
        Node tree = which switch
        {
            "alias" => Selecting(new AliasRef(null!)),
            "table" => Selecting(new IntLit(1), from: new TableRef(null!)),
            "table-alias-bare" => Selecting(new IntLit(1), from: new TableRef(null!, null, true)),
            "column" => Selecting(new ColumnRef(null!)),
            "named" => Selecting(new NamedParam(null!, 1)),
            "group" => Selecting(new Group(null!)),
            "list" => new Select([null!]),
            "and" => Selecting(new And(new BoolLit(true), null!)),
            _ => throw new ArgumentOutOfRangeException(nameof(which)),
        };

        foreach (var (where, provider) in Sites)
        {
            await using var open = await OpenTarget.OpenAsync(where, provider);

            var error = Sync.Throws<ArgumentException>(() => open.Target.ScalarAsync<int>(tree));

            Assert.Equal("statement", error.ParamName);
            Assert.Contains(expected, error.Message, StringComparison.Ordinal);
            Assert.Empty(open.Store.Commands);
        }
    }
}
