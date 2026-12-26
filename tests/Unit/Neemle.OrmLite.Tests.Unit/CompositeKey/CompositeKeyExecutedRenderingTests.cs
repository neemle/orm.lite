using System.Reflection;
using static Neemle.OrmLite.Tests.CompositeKey.CompositeKeySources;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests.Unit.CompositeKey;

public sealed class CompositeKeyExecutedRenderingTests
{
    [Fact(
        DisplayName = "AC6 [SEC] a composite-key entity is refused at generation and its repository has no get, "
        + "update or delete by key")]
    public void The_composite_entity_is_refused_and_has_no_member_that_takes_a_key()
    {
        var (diagnostics, _, output) = Run(LineWithQueries);
        var refusal = Assert.Single(diagnostics, d => d.Id == "ORMLITE022");
        Assert.Contains("'Line'", refusal.GetMessage(), StringComparison.Ordinal);
        var names = GeneratedModel.Of(output, unlisted: true).Class("LineOrm")
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(m => m.Name)
            .ToArray();
        Assert.DoesNotContain("GetAsync", names);
        Assert.DoesNotContain("UpdateAsync", names);
        Assert.DoesNotContain("DeleteAsync", names);
    }
}
