using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class OrphanBinderNameTests
{
    [Fact(DisplayName = "an entity named like a generated binder keeps its name and the binder gets the suffix")]
    public void The_colliding_binder_is_suffixed()
    {
        var run = MappingGenerator.Run(
            "[Table(\"r_binds\")] public class BindOrphan0 { public Guid Id { get; set; } }");

        var dense = string.Concat(run.Generated.Where(c => !char.IsWhiteSpace(c)));
        Assert.Empty(run.Diagnostics);
        Assert.Contains("BindOrphan0_()=>new(BindOrphan0Orm.Descriptor", dense);
        Assert.Contains("RegisterEntity(BindOrphan0_());", dense);
        Assert.DoesNotContain("RegisterEntity(BindOrphan0());", dense);
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }
}
