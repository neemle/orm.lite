using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 AC6 on the Unit tier, the build-time side: the generator's scan lists UpdateData and DeleteDataWhere (the predicate
// form, a member of its own name since ORML-379) as lossy, so ORMLITE017 reports a Reversible declaration that holds
// one.
public sealed class DataOpScanTests
{
    private const string Header = "using System; using Neemle.OrmLite; using Neemle.OrmLite.Nodes; namespace Fixture;\n";

    private static readonly Lazy<MetadataReference[]> References = new(() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(ViewAttribute).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    private static string Mig(string name, string reversibility, string body) =>
        $"[Migration(\"0001_{name}\", Reversibility.{reversibility})] public sealed class {name} : Migration {{ public override void Up(MigrationBuilder b) {{ {body} }} }}\n";

    private static ImmutableArray<Diagnostic> Generate(string source) =>
        CSharpGeneratorDriver.Create([new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator()])
            .RunGenerators(CSharpCompilation.Create(
                "DataOpScanFixture", [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)))
            .GetRunResult().Diagnostics;

    private const string Update =
        "b.UpdateData(\"t\", [ColumnAssignment.Set(\"a\", ColumnValue.Integer(1))], ColumnPredicate.Always());";

    private const string Delete = "b.DeleteDataWhere(\"t\", ColumnPredicate.Always());";

    [Fact(DisplayName = "ORML-284 AC6 a Reversible migration that holds an UpdateData or a DeleteDataWhere is reported by name as lossy")]
    public void The_scan_lists_both_members()
    {
        var update = Assert.Single(Generate(Mig("Upd", "Reversible", Update)).Where(d => d.Id == "ORMLITE017")).GetMessage();
        var delete = Assert.Single(Generate(Mig("Del", "Reversible", Delete)).Where(d => d.Id == "ORMLITE017")).GetMessage();

        Assert.Contains("UpdateData", update, StringComparison.Ordinal);
        Assert.Contains("DeleteDataWhere", delete, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-284 AC6 an Irreversible declaration is not reported")]
    public void Irreversible_is_silent()
    {
        Assert.DoesNotContain(Generate(Mig("Upd", "Irreversible", Update + Delete)), d => d.Id == "ORMLITE017");
    }
}
