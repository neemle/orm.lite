using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary> ORML-359 (F1 D2): the PostgreSQL row mapper of the foreign-key read. A pure function over the rows of
/// pg_constraint (name, local columns, target namespace, relation and columns, delete, update and match codes,
/// deferrable, deferred, validated, enforced, partition child), so the codes are pinned here and the real catalogue
/// text is pinned in the Integration tier. </summary>
public sealed class PostgresSchemaForeignKeysTests
{
    private static object?[] Row(string name = "fk_a", string[]? columns = null, string space = "public",
        string table = "parents", string[]? targets = null, string onDelete = "a", string onUpdate = "a",
        string match = "s", bool deferrable = false, bool deferred = false, bool validated = true,
        bool enforced = true, bool partition = false) =>
        [name, columns ?? ["parent_id"], space, table, targets ?? ["id"], onDelete, onUpdate, match, deferrable,
            deferred, validated, enforced, partition];

    private static IReadOnlyList<SchemaObservedForeignKey> Keys(params object?[][] rows) =>
        PostgresSchemaForeignKeys.Map(rows).GetKnown();

    [Fact(DisplayName = "ORML-359 a plain key maps to its name, its columns in key order and its target")]
    public void A_plain_key_maps()
    {
        var key = Assert.Single(Keys(Row(columns: ["b", "a"], targets: ["y", "x"], space: "other", table: "t")));

        Assert.Equal("fk_a", key.Name);
        Assert.Equal(["b", "a"], key.Columns);
        Assert.Equal(("other", "t"), (key.Target.Namespace, key.Target.Table));
        Assert.Equal(["y", "x"], key.Target.Columns);
        Assert.Equal(
            new SchemaObservedKeyActions(SchemaForeignKeyAction.NoAction, SchemaForeignKeyAction.NoAction, true),
            key.Actions);
    }

    [Theory(DisplayName = "ORML-359 every confdeltype and confupdtype code maps to its action")]
    [InlineData("a", SchemaForeignKeyAction.NoAction)]
    [InlineData("r", SchemaForeignKeyAction.Restrict)]
    [InlineData("c", SchemaForeignKeyAction.Cascade)]
    [InlineData("n", SchemaForeignKeyAction.SetNull)]
    [InlineData("d", SchemaForeignKeyAction.SetDefault)]
    public void Every_action_code_maps(string code, SchemaForeignKeyAction expected)
    {
        var key = Assert.Single(Keys(Row(onDelete: code, onUpdate: code)));

        Assert.Equal((expected, expected), (key.Actions.OnDelete, key.Actions.OnUpdate));
    }

    [Theory(DisplayName = "ORML-359 a key carrying anything a declaration cannot state is not plain")]
    [InlineData("full")]
    [InlineData("partial")]
    [InlineData("deferrable")]
    [InlineData("deferred")]
    [InlineData("not-valid")]
    [InlineData("not-enforced")]
    public void A_key_with_extras_is_not_plain(string extra)
    {
        var row = extra switch
        {
            "full" => Row(match: "f"),
            "partial" => Row(match: "p"),
            "deferrable" => Row(deferrable: true),
            "deferred" => Row(deferrable: true, deferred: true),
            "not-valid" => Row(validated: false),
            _ => Row(enforced: false),
        };

        Assert.False(Assert.Single(Keys(row)).Actions.Plain);
    }

    [Fact(DisplayName =
        "ORML-359 the key of a partition is inherited, so the table's keys are unsupported, not " +
        "guessed")]
    public void A_partition_key_is_unsupported()
    {
        var fact = PostgresSchemaForeignKeys.Map([Row(), Row(name: "fk_b", partition: true)]);

        Assert.Equal(SchemaKnowledge.Unsupported, fact.Knowledge);
        Assert.Equal("partition-key", fact.Reason);
    }

    [Fact(DisplayName = "ORML-359 an action code the model does not know is unsupported")]
    public void An_unknown_code_is_unsupported()
    {
        var fact = PostgresSchemaForeignKeys.Map([Row(onUpdate: "x")]);

        Assert.Equal((SchemaKnowledge.Unsupported, "key-action"), (fact.Knowledge, fact.Reason));
    }

    [Fact(DisplayName = "ORML-359 no row is a known empty key set")]
    public void No_rows_is_known_empty()
    {
        Assert.Empty(Keys());
    }
}
