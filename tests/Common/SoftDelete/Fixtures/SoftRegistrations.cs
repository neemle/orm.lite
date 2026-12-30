using Neemle.OrmLite;

namespace Neemle.OrmLite.Tests.SoftDelete.Fixtures;

internal static class SoftRegistrations
{
    internal static void Register()
    {
        var soft = new SoftDeleteMeta("DeletedAt");
        OrmMeta.Register<SoftRoot>(SoftRoot.Table, SoftRoot.Column, SoftRoot.Columns, soft);
        OrmMeta.Register<SoftChild>(SoftChild.Table, SoftChild.Column, SoftChild.Columns, soft);
        OrmMeta.Register<SoftOther>(SoftOther.Table, SoftOther.Column, SoftOther.Columns, soft);
        OrmMeta.Register<SoftReferrer>(SoftReferrer.Table, SoftReferrer.Column, SoftReferrer.Columns);
    }
}
