using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary>
/// ORML-359 (F1 D2): the SQLite mapper of the foreign-key read. A pure function over the rows of
/// pragma_foreign_key_list (id, seq, table, from, to, on_update, on_delete, match) and the table's own CREATE text,
/// which alone carries a key's name and any DEFERRABLE or MATCH clause. The real pragma output is pinned in the
/// Integration tier.
/// </summary>
public sealed class SqliteSchemaForeignKeysTests
{
    private static object?[] Row(long id, long seq, string table, string from, string? to,
        string onUpdate = "NO ACTION",
        string onDelete = "NO ACTION") => [id, seq, table, from, to, onUpdate, onDelete, "NONE"];

    private static SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> Map(string sql, params object?[][] rows) =>
        SqliteSchemaForeignKeys.Map(rows, SqliteSqlText.ParseTable(sql));

    private const string Named =
        "CREATE TABLE \"c\" (\"id\" text NOT NULL PRIMARY KEY, \"p\" text, CONSTRAINT \"fk_c_p\" FOREIGN KEY (\"p\") "
        + "REFERENCES \"parents\" (\"id\") ON DELETE CASCADE)";

    [Fact(DisplayName =
        "ORML-359 a named table-level key maps with its name, its action and the main namespace left " +
        "null")]
    public void A_named_key_maps()
    {
        var key = Assert.Single(Map(Named, Row(0, 0, "parents", "p", "id", onDelete: "CASCADE")).GetKnown());

        Assert.Equal("fk_c_p", key.Name);
        Assert.Equal(["p"], key.Columns);
        Assert.Equal((null, "parents"), (key.Target.Namespace, key.Target.Table));
        Assert.Equal(
            new SchemaObservedKeyActions(SchemaForeignKeyAction.Cascade, SchemaForeignKeyAction.NoAction, true),
            key.Actions);
    }

    [Fact(DisplayName =
        "ORML-359 keys are paired to their names by what they join, not by the pragma's " +
        "reverse-numbered ids")]
    public void Names_follow_the_join_not_the_id()
    {
        const string sql = "CREATE TABLE \"c\" (\"id\" text PRIMARY KEY, \"a\" text, \"b\" text, "
            + "CONSTRAINT \"fk_a\" FOREIGN KEY (\"a\") REFERENCES \"pa\" (\"id\"), "
            + "CONSTRAINT \"fk_b\" FOREIGN KEY (\"b\") REFERENCES \"pb\" (\"id\"))";

        var keys = Map(sql, Row(0, 0, "pb", "b", "id"), Row(1, 0, "pa", "a", "id")).GetKnown();

        Assert.Equal(["fk_b", "fk_a"], keys.Select(k => k.Name));
        Assert.Equal(["pb", "pa"], keys.Select(k => k.Target.Table));
    }

    [Fact(DisplayName = "ORML-359 a composite key keeps its columns in pragma position order")]
    public void A_composite_key_keeps_its_order()
    {
        const string sql = "CREATE TABLE \"c\" (\"a\" text, \"b\" text, CONSTRAINT \"fk\" FOREIGN KEY (\"a\", \"b\") "
            + "REFERENCES \"p\" (\"y\", \"x\"))";

        var key = Assert.Single(Map(sql, Row(0, 1, "p", "b", "x"), Row(0, 0, "p", "a", "y")).GetKnown());

        Assert.Equal(["a", "b"], key.Columns);
        Assert.Equal(["y", "x"], key.Target.Columns);
    }

    [Fact(DisplayName = "ORML-359 an inline REFERENCES has no name unless a CONSTRAINT clause names it")]
    public void An_inline_key_may_have_no_name()
    {
        const string sql = "CREATE TABLE \"c\" (\"id\" text PRIMARY KEY, \"a\" text REFERENCES \"pa\" (\"id\"), "
            + "\"b\" text CONSTRAINT \"fk_b\" REFERENCES \"pb\" (\"id\"))";

        var keys = Map(sql, Row(0, 0, "pb", "b", "id"), Row(1, 0, "pa", "a", "id")).GetKnown();

        Assert.Equal(["fk_b", null], keys.Select(k => k.Name));
        Assert.All(keys, k => Assert.True(k.Actions.Plain));
    }

    [Theory(DisplayName = "ORML-359 DEFERRABLE and MATCH make a key not plain; NOT DEFERRABLE does not")]
    [InlineData(" DEFERRABLE INITIALLY DEFERRED", false)]
    [InlineData(" DEFERRABLE INITIALLY IMMEDIATE", false)]
    [InlineData(" MATCH FULL", false)]
    [InlineData(" NOT DEFERRABLE INITIALLY IMMEDIATE", true)]
    [InlineData("", true)]
    public void Deferrable_and_match_are_not_plain(string clause, bool plain)
    {
        var sql = "CREATE TABLE \"c\" (\"p\" text, CONSTRAINT \"fk\" FOREIGN KEY (\"p\") "
            + "REFERENCES \"parents\" (\"id\")" + clause + ")";

        var key = Assert.Single(Map(sql, Row(0, 0, "parents", "p", "id")).GetKnown());

        Assert.Equal(plain, key.Actions.Plain);
    }

    [Fact(DisplayName = "ORML-359 the names of the text and of the pragma agree through the ASCII case fold")]
    public void The_pairing_folds_ascii_case()
    {
        const string sql = "CREATE TABLE \"c\" (\"P\" text, CONSTRAINT \"fk\" FOREIGN KEY (\"P\") "
            + "REFERENCES \"Parents\" (\"ID\"))";

        var key = Assert.Single(Map(sql, Row(0, 0, "parents", "p", "id")).GetKnown());

        Assert.Equal("fk", key.Name);
    }

    [Theory(DisplayName = "ORML-359 every action text of the pragma maps to its action, SET DEFAULT included")]
    [InlineData("NO ACTION", SchemaForeignKeyAction.NoAction)]
    [InlineData("RESTRICT", SchemaForeignKeyAction.Restrict)]
    [InlineData("CASCADE", SchemaForeignKeyAction.Cascade)]
    [InlineData("SET NULL", SchemaForeignKeyAction.SetNull)]
    [InlineData("SET DEFAULT", SchemaForeignKeyAction.SetDefault)]
    public void Every_action_text_maps(string text, SchemaForeignKeyAction expected)
    {
        var key = Assert.Single(Map(Named, Row(0, 0, "parents", "p", "id", onUpdate: text, onDelete: text)).GetKnown());

        Assert.Equal((expected, expected), (key.Actions.OnDelete, key.Actions.OnUpdate));
    }

    [Fact(DisplayName = "ORML-359 a key whose target names no columns is unsupported, not resolved by a guess")]
    public void An_implicit_target_is_unsupported()
    {
        const string sql = "CREATE TABLE \"c\" (\"p\" text REFERENCES \"parents\")";

        var fact = Map(sql, Row(0, 0, "parents", "p", null));

        Assert.Equal((SchemaKnowledge.Unsupported, "implicit-key-target"), (fact.Knowledge, fact.Reason));
    }

    [Fact(DisplayName = "ORML-359 a key the CREATE text cannot be attributed to leaves the keys unknown")]
    public void An_unattributable_key_is_unknown()
    {
        var fact = Map("CREATE TABLE \"c\" (\"p\" text)", Row(0, 0, "parents", "p", "id"));

        Assert.Equal((SchemaKnowledge.Unknown, "foreign-key-definition"), (fact.Knowledge, fact.Reason));
    }

    [Fact(DisplayName = "ORML-359 a table whose definition cannot be read has unknown keys; none is a known empty set")]
    public void No_definition_is_unknown_and_no_rows_is_empty()
    {
        var unknown = SqliteSchemaForeignKeys.Map([], null);
        var empty = Map("CREATE TABLE \"c\" (\"p\" text)");

        Assert.Equal(SchemaKnowledge.Unknown, unknown.Knowledge);
        Assert.Empty(empty.GetKnown());
    }

    [Fact(DisplayName = "ORML-359 a CHECK expression that spells REFERENCES is not a key")]
    public void A_check_clause_is_not_a_key()
    {
        const string sql = "CREATE TABLE \"c\" (\"p\" text CHECK (\"p\" <> 'REFERENCES'))";

        Assert.Empty(Map(sql).GetKnown());
    }
}
