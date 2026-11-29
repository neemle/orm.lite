namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>ORML-120 AC-120-01/02/03: the generated insert of a database-generated key and its refusals.</summary>
public sealed class GeneratedKeyGeneratorTests
{
    private static string Entity(string members) => "[Table(\"counters\")] public class Counter { " + members + " public string Name { get; set; } = \"\"; }";

    [Fact(DisplayName = "AC-120-02 a long generated key is declared on the descriptor and set on the entity after the insert")]
    public void A_long_key_is_assigned_as_it_comes_back()
    {
        var result = Generate.Run(Entity("[Key, DatabaseGenerated] public long Id { get; set; }"));

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = result.Flat();
        Assert.Contains(".GeneratedKey()", text);
        Assert.Contains("OrmExec.InsertEntityAsync(db, Descriptor, e, Values, (row, value) => row.Id = value);", text);
        Assert.Contains("OrmExec.InsertEntityAsync(db, conn, Descriptor, e, Values, (row, value) => row.Id = value);", text);
    }

    [Fact(DisplayName = "AC-120-02 an int generated key is narrowed with a checked conversion")]
    public void An_int_key_is_narrowed()
    {
        var result = Generate.Run(Entity("[Key, DatabaseGenerated] public int Id { get; set; }"));

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains("(row, value) => row.Id = System.Convert.ToInt32(value)", result.Flat());
    }

    [Fact(DisplayName = "AC-120-03 a plain [Key] model is unchanged: no generated key, the plain insert")]
    public void A_plain_key_is_not_generated()
    {
        var result = Generate.Run(Entity("[Key] public long Id { get; set; }"));

        Assert.Empty(result.Diagnostics);
        Assert.DoesNotContain(".GeneratedKey()", result.Text);
        Assert.Contains("OrmExec.InsertEntityAsync(db, Descriptor, e, Values);", result.Flat());
    }

    [Theory(DisplayName = "AC-120-03 [DatabaseGenerated] anywhere but on the sole non-nullable int or long key is ORMLITE041")]
    [InlineData("[Key, DatabaseGenerated] public string Id { get; set; } = \"\";", "is not a non-nullable int or long")]
    [InlineData("[Key, DatabaseGenerated] public long? Id { get; set; }", "is not a non-nullable int or long")]
    [InlineData("[Key, DatabaseGenerated] public Guid Id { get; set; }", "is not a non-nullable int or long")]
    [InlineData("[Key] public long Id { get; set; } [DatabaseGenerated] public long Other { get; set; }", "the one and only key")]
    [InlineData("[Key, DatabaseGenerated] public long Id { get; set; } [DatabaseGenerated] public long Other { get; set; }", "the one and only key")]
    [InlineData("[Key(Order = 1), DatabaseGenerated] public long A { get; set; } [Key(Order = 2)] public long B { get; set; }", "the one and only key")]
    [InlineData("[Key, DatabaseGenerated] public long Id { get; set; } [Key] private long Lost { get; set; }", "the one and only key")]
    [InlineData("[Key, DatabaseGenerated] public long Id { get; init; }", "is init-only")]
    [InlineData("[Key] public long Id { get; set; } [NotAColumn, DatabaseGenerated] public long Other { get; set; }", "'Other' is not a mapped column")]
    public void Unsupported_declarations_are_generator_errors(string members, string reason)
    {
        var result = Generate.Run(Entity(members));

        var error = result.Single("ORMLITE041");
        Assert.Contains("'Counter'", error.GetMessage());
        Assert.Contains(reason, error.GetMessage());
        Assert.DoesNotContain(".GeneratedKey()", result.Text);
    }

    [Fact(DisplayName = "AC-120-03 a table whose only column is the generated key is ORMLITE041 (codex 803 finding 1)")]
    public void A_key_only_table_is_refused()
    {
        var result = Generate.Run("[Table(\"ids\")] public class IdRow { [Key, DatabaseGenerated] public long Id { get; set; } }");

        Assert.Contains("no column besides the key", result.Single("ORMLITE041").GetMessage());
        Assert.DoesNotContain(".GeneratedKey()", result.Text);
    }

    [Fact(DisplayName = "AC-120-03 [DatabaseGenerated] on a view is ORMLITE041")]
    public void A_view_is_not_written()
    {
        var result = Generate.Run("[View(\"cv\")] public class CounterView { [Key, DatabaseGenerated] public long Id { get; set; } }");

        Assert.Contains("a view is not written", result.Single("ORMLITE041").GetMessage());
    }
}
