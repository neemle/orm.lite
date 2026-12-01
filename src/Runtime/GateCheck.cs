#nullable enable
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Neemle.OrmLite;

/// <summary>
/// The ordering check of a write that leases its own connection: it waits, holding nothing and taking no ticket, while
/// the database's gate is raised, and only then queues for the SQLite writer gate. Called at the owned writer sites
/// after the replica refusal and before <see cref="ISqlProvider.EnterWriteAsync"/>; never on a borrowed connection, a
/// unit of work, a migration unit, a stream or a read, which already hold a ticket or are gated at their own open.
/// A data source that is not gated has no gate to wait for.
/// </summary>
internal static class GateCheck
{
    internal static ValueTask WaitAsync(DbDataSource source, CancellationToken ct = default) =>
        source is GatedDataSource gated ? gated.Gate.WaitLoweredAsync(ct) : ValueTask.CompletedTask;
}
