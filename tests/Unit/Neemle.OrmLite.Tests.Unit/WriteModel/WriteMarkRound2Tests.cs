namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>
/// Fresh §803 pass 2 round 2 follow-ups. R2-F1 (ORML-248): a [Version] or [DatabaseGenerated] mark on an indexer, the
/// entity's own or a base class's, is refused like any mark on a property that is not a column. R2-F3 (ORML-250): a sole
/// [Key(Order = n)] above 1 is ORMLITE040, and, as its message says, no keyed get, update or delete is generated.
/// </summary>
public sealed class WriteMarkRound2Tests
{
    [Theory(DisplayName = "AC-120/121 a write mark on an inherited indexer is ORMLITE041/042 naming the indexer (R2-F1)")]
    [InlineData("Version", "ORMLITE042")]
    [InlineData("DatabaseGenerated", "ORMLITE041")]
    public void A_write_mark_on_an_inherited_indexer_is_refused(string mark, string id)
    {
        var result = Generate.Run("""
            public abstract class Indexed { [MARK] public long this[int index] { get => 1L; set { } } }
            [Table("indexed_docs")] public class Doc : Indexed { [Key] public long Id { get; set; } public string Title { get; set; } = ""; }
            """.Replace("MARK", mark));

        var error = result.Single(id);
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("'this[]' is an indexer, not a mapped column", error.GetMessage());
        Assert.Empty(result.CompileErrors);
    }

    [Fact(DisplayName = "AC-120/121 an unmarked indexer stays out of the mapping and raises nothing (R2-F1)")]
    public void An_unmarked_indexer_is_left_alone()
    {
        var result = Generate.Run("""
            [Table("indexed_notes")] public class Note { [Key] public long Id { get; set; } public string Title { get; set; } = ""; [Obsolete] public long this[int index] { get => 1L; set { } } }
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains("OrmExec.GetAsync(db, Descriptor, key, Map)", result.Flat());
    }

    [Fact(DisplayName = "AC-119-04 a sole key numbered above 1 is ORMLITE040 and gets no keyed get, update or delete (R2-F3)")]
    public void A_sole_key_numbered_above_one_gets_no_keyed_members()
    {
        var result = Generate.Run(
            "[Table(\"parts\")] public class Part { [Key(Order = 2)] public Guid Id { get; set; } public int Qty { get; set; } }");

        Assert.Contains("No keyed get, update or delete is generated", result.Single("ORMLITE040").GetMessage());
        var text = result.Flat();
        Assert.Contains("InsertEntityAsync", text);
        Assert.DoesNotContain("GetAsync(", text);
        Assert.DoesNotContain("UpdateAsync(", text);
        Assert.DoesNotContain("DeleteAsync(", text);
    }
}
