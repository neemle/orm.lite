// §803 FULL proposal (ORML-119/120/121/127, FULL pass 3, round 1); placed unchanged except mechanical fixes for QA execution.
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

public sealed class InheritedWriteOverridesP3Tests
{
    private static string Source(
        string mark, string property, bool excluded)
    {
        var keyOnOverride = property == "Id" ? "[Key]" : "";
        var otherKey = property == "Id"
            ? ""
            : "[Key] public long Id { get; set; }";
        var exclusion = excluded ? "[NotAColumn]" : "";

        return $$"""
            public abstract class Base
            {
                [{{mark}}]
                public virtual long {{property}} { get; set; }
            }

            [Table("p3_override_rows")]
            public sealed class Row : Base
            {
                {{otherKey}}
                {{keyOnOverride}}
                {{exclusion}}
                public override long {{property}}
                {
                    get => base.{{property}};
                    set => base.{{property}} = value;
                }

                public string Note { get; set; } = "";
            }
            """;
    }

    [Theory]
    [InlineData("Version", "Revision", ".RowVersion(\"Revision\")")]
    [InlineData("DatabaseGenerated", "Id", ".GeneratedKey()")]
    public void An_override_retains_inherited_write_metadata(
        string mark, string property, string declaration)
    {
        var result = Generate.Run(Source(mark, property, false));

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains(declaration, result.Text);
    }

    [Theory]
    [InlineData("Version", "Revision", "ORMLITE042")]
    [InlineData("DatabaseGenerated", "Id", "ORMLITE041")]
    public void Excluding_an_inherited_write_property_is_diagnosed(
        string mark, string property, string diagnostic)
    {
        var result = Generate.Run(Source(mark, property, true));

        Assert.Empty(result.CompileErrors);
        Assert.Contains(result.Diagnostics, d => d.Id == diagnostic);
    }

    [Theory]
    [InlineData("Version", "Revision")]
    [InlineData("DatabaseGenerated", "Id")]
    public void Graph_save_of_an_overridden_write_property_is_diagnosed(
        string mark, string property)
    {
        var diagnostics = Generate.Analyze(
            new GraphSaveWriteModelAnalyzer(),
            Source(mark, property, false) + """
                
                public static class Calls
                {
                    public static
                        System.Threading.Tasks.Task<GraphSaveResult> Save(
                            OrmContext db,
                            GraphSaveRequest<Row> request)
                        => GraphSave.SaveAsync(db, request);
                }
                """);

        Assert.Contains(diagnostics, d => d.Id == "ORMLITE043");
    }
}
