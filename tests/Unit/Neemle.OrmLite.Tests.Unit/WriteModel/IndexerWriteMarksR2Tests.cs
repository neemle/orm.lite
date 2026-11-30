// §803 FULL proposal (ORML-119/120/121/127, FULL pass 2, round 2); placed unchanged except mechanical fixes for QA execution.
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

public sealed class IndexerWriteMarksR2Tests
{
    [Theory]
    [InlineData("Version", "ORMLITE042")]
    [InlineData("DatabaseGenerated", "ORMLITE041")]
    public void A_write_mark_on_an_indexer_must_be_refused(
        string attribute,
        string diagnosticId)
    {
        var source = """
            [Table("review_indexer_marks")]
            public sealed class Document
            {
                [Key]
                public long Id { get; set; }

                public string Title { get; set; } = "";

                [WRITE_MARK]
                public long this[int index]
                {
                    get => 1L;
                    set { }
                }
            }
            """.Replace("WRITE_MARK", attribute);

        var result = Generate.Run(source);

        Assert.Empty(result.CompileErrors);
        Assert.Contains(
            result.Diagnostics,
            diagnostic =>
                diagnostic.Id == diagnosticId &&
                diagnostic.Severity == DiagnosticSeverity.Error);
    }
}
