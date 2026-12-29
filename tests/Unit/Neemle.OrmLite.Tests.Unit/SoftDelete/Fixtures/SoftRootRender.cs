using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.SoftDelete.Fixtures;

namespace Neemle.OrmLite.Tests.Unit.SoftDelete.Fixtures;

internal static class SoftRootRender
{
    static SoftRootRender() => SoftRegistrations.Register();

    public static Query<SoftRoot> Roots() => new(
        TestContext.Of(new NeverUsedDataSource(), PostgresProvider.Instance),
        SoftRoot.Map);
}
