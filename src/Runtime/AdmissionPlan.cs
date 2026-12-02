#nullable enable
namespace Neemle.OrmLite;

/// <summary>
/// What <c>OrmLite.OpenAsync</c> hands a <see cref="GatedDataSource"/> to decide, once per lane, the admission queue in
/// front of that lane's pool: the limit the operator set for the lane, if any. A data source built by hand has no
/// plan, and its lanes are not limited.
/// </summary>
internal sealed class AdmissionPlan(int? request, int? background)
{
    internal int? Explicit(DbLaneKind lane) => lane switch
    {
        DbLaneKind.Request => request,
        DbLaneKind.Background => background,
        _ => null,
    };
}
