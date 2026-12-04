using System.Reflection;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class MaterializedViewDeclarationTests
{
    // The declarations as a consumer writes them (the Integration tier's MvSnapshot and MvPlain carry the same attributes).
    [View("mv_snapshot", Materialized = true)]
    private sealed class Snapshot;

    [View("mv_plain")]
    private sealed class Plain;

    [Fact(DisplayName = "the compiled consumer keeps the declaration:" +
        " mv_snapshot is declared materialized, mv_plain is not")]
    public void The_declaration_is_compiled_in()
    {
        Assert.True(typeof(Snapshot).GetCustomAttribute<ViewAttribute>()!.Materialized);
        Assert.False(typeof(Plain).GetCustomAttribute<ViewAttribute>()!.Materialized);
    }
}
