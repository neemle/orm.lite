using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-288 on the Unit tier: the PostgreSQL text (AC1, AC2, AC6), the StoredFunction capability and its refusal before
// any statement runs on SQLite (AC2, AC7), and the SQLite spellings that do not exist (AC5).
public sealed class StoredObjectsRenderTests
{
    private static string Text(Node node) => Assert.Single(DdlCompiler.Compile(node, PostgresProvider.Instance)).Text;

    [Theory(DisplayName = "PostgreSQL drops a trigger with IF EXISTS by default and without it when asked, naming its table")]
    [InlineData(true, "DROP TRIGGER IF EXISTS \"tr_audit\" ON \"orders\"")]
    [InlineData(false, "DROP TRIGGER \"tr_audit\" ON \"orders\"")]
    public void A_trigger_is_dropped_on_its_table(bool ifExists, string expected) =>
        Assert.Equal(expected, Text(new DropTrigger("orders", "tr_audit", ifExists)));

    [Theory(DisplayName = "PostgreSQL drops a function by name with empty parentheses, so an overload with arguments stays, and never cascades")]
    [InlineData(true, "DROP FUNCTION IF EXISTS \"fn_audit\"()")]
    [InlineData(false, "DROP FUNCTION \"fn_audit\"()")]
    public void A_function_is_dropped_by_its_empty_signature(bool ifExists, string expected)
    {
        var text = Text(new DropFunction("fn_audit", ifExists));

        Assert.Equal(expected, text);
        Assert.DoesNotContain("CASCADE", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "a name holding a double quote is quoted by doubling it")]
    public void A_quote_in_a_name_is_doubled()
    {
        Assert.Equal("DROP TRIGGER IF EXISTS \"a\"\"b\" ON \"c\"\"d\"", Text(new DropTrigger("c\"d", "a\"b")));
        Assert.Equal("DROP FUNCTION IF EXISTS \"a\"\"b\"()", Text(new DropFunction("a\"b")));
    }

    [Fact(DisplayName = "a 64-byte trigger, function or table name of a drop is refused by kind, and 63 bytes are written")]
    public void A_long_name_is_refused()
    {
        var kept = new string('n', 63);
        var name = kept + "n";
        (Func<string, Node> Build, string Kind)[] drops =
        [
            (n => new DropTrigger("t", n), "trigger"),
            (n => new DropFunction(n), "function"),
            (n => new DropTrigger(n, "g"), "table"),
        ];

        foreach (var (build, kind) in drops)
        {
            var refusal = Assert.Throws<IdentifierTooLongException>(() => Text(build(name)));

            Assert.Equal((kind, name, 64, 63), (refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
            Assert.Contains(kept, Text(build(kept)), StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "the builder renders both drops in order through the PostgreSQL provider")]
    public void The_builder_renders_in_order()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).DropTrigger("t", "g").DropFunction("f");

        Assert.Equal(
            ["DROP TRIGGER IF EXISTS \"g\" ON \"t\"", "DROP FUNCTION IF EXISTS \"f\"()"],
            DdlCompiler.Render(builder.Nodes, PostgresProvider.Instance));
    }

    [Fact(DisplayName = "StoredFunction is Native on PostgreSQL and None on SQLite, and both manifests say so")]
    public void The_capability_levels_and_manifests_agree()
    {
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.StoredFunction));
        Assert.Equal(Support.None, SqliteProvider.Instance.Capabilities.Of(Capability.StoredFunction));
        Assert.Contains("StoredFunction=Native", PostgresProvider.Instance.Capabilities.Manifest());
        Assert.Contains("StoredFunction=None", SqliteProvider.Instance.Capabilities.Manifest());
        var values = Enum.GetValues<Capability>();
        Assert.Equal(Capability.ObjectComment, values[Array.IndexOf(values, Capability.StoredFunction) - 1]);
    }

    [Fact(DisplayName = "SQLite refuses DropFunction by capability, at the top and inside a Script, and DropTrigger passes validation")]
    public void Sqlite_refuses_the_function_walk()
    {
        var planner = SqliteProvider.Instance.Planner!;
        var drop = new DropFunction("f");

        var direct = Assert.Throws<CapabilityNotSupportedException>(() => planner.Validate([drop]));
        var inner = Assert.Throws<CapabilityNotSupportedException>(() => planner.Validate([new Script([drop])]));

        Assert.Equal("sqlite", direct.Provider);
        Assert.Equal("DropFunction", direct.Node);
        Assert.Equal(Capability.StoredFunction, direct.Capability);
        Assert.Equal(Capability.StoredFunction, inner.Capability);
        planner.Validate([new DropTrigger("t", "g")]);
    }

    [Fact(DisplayName = "a run refuses a SQLite DropFunction after an earlier operation before it opens a connection, so no statement of the unit runs")]
    public async Task A_run_refuses_before_any_connection()
    {
        var source = new ScriptedDataSource();
        var table = new CreateTable("late", [new ColumnDef("id", new TypeRef(ColumnType.Int32), false, true)]);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.ApplyAsync(source, SqliteProvider.Instance, [table, new DropFunction("f")]));

        Assert.Equal(Capability.StoredFunction, refusal.Capability);
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName = "SQLite has no static text for DropTrigger (it is planned against the catalogue) and its serializer has no spelling for a function")]
    public void Sqlite_has_no_static_spelling()
    {
        var planned = Assert.Throws<NotSupportedException>(() => DdlCompiler.Compile(new DropTrigger("t", "g"), SqliteProvider.Instance));
        Assert.Contains("MigrationRunner", planned.Message, StringComparison.Ordinal);
        Assert.Contains("DropTrigger", planned.Message, StringComparison.Ordinal);

        Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.CreateSerializer().Serialize(new DropFunction("f")));
        Assert.Equal(Disposition.Planned, SqliteDispositions.Of(new DropTrigger("t", "g")));
        Assert.Equal(Disposition.Refused, SqliteDispositions.Of(new DropFunction("f")));
    }
}
