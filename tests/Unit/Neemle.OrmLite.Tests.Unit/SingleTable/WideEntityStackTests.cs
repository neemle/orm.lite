using System.Runtime.ExceptionServices;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-517 (Architecture Decision 0e5edb0e v1, D2): a family of 100 or more variants ended in ORMLITE031
// InsufficientExecutionStackException. The bisect (recorded on the item) found the depth in the COLUMNS of one entity, not in
// the variants: the descriptor of an entity is one call chain with a link per column, a family's root has the union of its
// variants' columns, and two augment passes of the generator rewrote the generated text with Roslyn's rewriter, one stack frame
// per link. A family of variants without columns, 400 plain entities and 400 one-variant families never crashed. The generator
// now splices the text. These tests run it on a thread with a FIXED small stack, so that they cannot pass by the luck of the
// host: at 160 KB the generator before the change failed from 50 columns on, and the one after needs less than 128 KB.
public sealed class WideEntityStackTests
{
    private const int StackKb = 160;

    private static T OnSmallStack<T>(Func<T> work)
    {
        T? result = default;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception e) { failure = e; }
        }, StackKb * 1024);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }

    private static MappingGenerator Run(string source) => OnSmallStack(() => MappingGenerator.Run(source));

    [Theory(DisplayName = "a family whose variants own one column each generates, at 150 and 400 variants, on a 160 KB stack")]
    [InlineData(150)]
    [InlineData(400)]
    public void A_family_with_many_union_columns_generates(int variants)
    {
        var run = Run(GeneratedSourceGoldenTests.Family(variants, true));

        Assert.Empty(run.Diagnostics);
        Assert.Contains("\"v" + (variants - 1) + "\" => V" + (variants - 1) + "Orm.Map(r)", run.Generated);
        Assert.Contains("\"C" + (variants - 1) + "\"", run.Generated);
    }

    [Theory(DisplayName = "an entity of 150 and of 400 columns generates on a 160 KB stack")]
    [InlineData(150)]
    [InlineData(400)]
    public void An_entity_with_many_columns_generates(int columns)
    {
        var run = Run(GeneratedSourceGoldenTests.Columns(columns));

        Assert.Empty(run.Diagnostics);
        Assert.Contains("\"C" + (columns - 1) + "\"", run.Generated);
    }

    [Theory(DisplayName = "150 and 400 variants without columns, 150 and 400 entities and 150 one-variant families generate on a 160 KB stack")]
    [InlineData(150)]
    [InlineData(400)]
    public void Many_variants_entities_and_families_generate(int count)
    {
        Assert.Empty(Run(GeneratedSourceGoldenTests.Family(count, false)).Diagnostics);
        Assert.Empty(Run(GeneratedSourceGoldenTests.Entities(count)).Diagnostics);
        Assert.Empty(Run(string.Concat(Enumerable.Range(0, count).Select(i =>
            "[SingleTable(\"f" + i + "\", \"kind\")] public abstract class R" + i + " { public Guid Id { get; set; } } "
            + "[Variant(\"a\")] public sealed class A" + i + " : R" + i + " { } "))).Diagnostics);
    }

    [Fact(DisplayName = "the generated source of a wide entity grows with its columns and no faster (150 columns against 400)")]
    public void The_generated_source_grows_linearly()
    {
        var narrow = Run(GeneratedSourceGoldenTests.Columns(150)).Generated.Length;
        var wide = Run(GeneratedSourceGoldenTests.Columns(400)).Generated.Length;

        Assert.InRange((double)wide / narrow, 2.0, 3.0);
    }

    private static string WideOneToOne(int columns) =>
        "[Table(\"owners\")] public class Owner { [Key] public int Id { get; set; } [InverseOneToOne(\"Owner\")] public Row? Row { get; set; } } "
        + "[Table(\"rows\")] public class Row { [Key] public int Id { get; set; } public int? OwnerId { get; set; } "
        + string.Concat(Enumerable.Range(0, columns).Select(i => "public string C" + i + " { get; set; } = \"\"; "))
        + "[OneToOne(\"OwnerId\", \"Row\")] [OneToOneUnique(\"uq_rows_owner\")] "
        + "[ForeignKey(\"fk_rows_owner\", Neemle.OrmLite.Nodes.ReferentialAction.Restrict)] public Owner? Owner { get; set; } }";

    [Theory(DisplayName = "an entity of many columns beside a one-to-one pair generates on a 160 KB stack and its generated source compiles")]
    [InlineData(150)]
    [InlineData(400)]
    public void A_wide_entity_in_a_one_to_one_document_generates(int columns)
    {
        var run = Run(WideOneToOne(columns));

        Assert.Empty(run.Diagnostics);
        Assert.Contains("\"C" + (columns - 1) + "\"", run.Generated);
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }
}
