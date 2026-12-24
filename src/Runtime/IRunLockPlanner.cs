namespace Neemle.OrmLite;

internal interface IRunLockPlanner : IMigrationPlanner
{
    IReadOnlyList<Statement> RunLockWait { get; }
}
