using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal interface IOnlineMigrationPlanner : IMigrationPlanner
{
    bool IsOnline(Node operation);

    Task<OnlinePlan> PlanOnlineAsync(DbConnection connection, Node operation, string? version, CancellationToken ct);

    Task VerifyOnlineAsync(DbConnection connection, Node operation, CancellationToken ct);
}
