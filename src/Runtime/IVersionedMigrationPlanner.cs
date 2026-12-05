using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// ORML-388: a planner whose unit is told which migration it applies. The version of a migration is what a unit
// records in the object a guarded operation creates (a sequence's marker), and what the unit's inverse reads back, so
// that a revert undoes only what its own migration made. The runner hands the version over when the planner states
// it; a planner that does not, or an operation that runs without a version, is begun the public way and the unit's
// version is null. Internal on purpose: the public IMigrationPlanner is unchanged.
internal interface IVersionedMigrationPlanner : IMigrationPlanner
{
    ValueTask<IMigrationUnit> BeginUnitAsync(
        DbConnection connection, IReadOnlyList<Node> operations, string? version, CancellationToken ct);
}
