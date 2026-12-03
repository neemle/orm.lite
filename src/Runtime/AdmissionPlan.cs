#nullable enable
namespace Neemle.OrmLite;

/// <summary>
/// What <c>OrmLite.OpenAsync</c> hands a <see cref="GatedDataSource"/> to decide, once per lane, the admission queue in
/// front of that lane's pool: the limit the operator set for the lane, the limit the provider's factory states as the
/// pool's default (null: none), and whether that default is one limit for the whole database. A data source built by
/// hand has no plan, and its lanes are not limited.
/// </summary>
internal sealed class AdmissionPlan(int? explicitRequest, int? explicitBackground, int? defaultRequest,
    int? defaultBackground, bool perDatabase)
{
    internal bool PerDatabase => perDatabase;

    internal int? Explicit(DbLaneKind lane) => lane switch
    {
        DbLaneKind.Request => explicitRequest,
        DbLaneKind.Background => explicitBackground,
        _ => null,
    };

    internal int? Default(DbLaneKind lane) => lane switch
    {
        DbLaneKind.Request => defaultRequest,
        DbLaneKind.Background => defaultBackground,
        _ => null,
    };
}
