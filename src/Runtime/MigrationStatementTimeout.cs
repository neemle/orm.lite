#nullable enable
using System;
using System.Data.Common;
using System.Runtime.CompilerServices;

namespace Neemle.OrmLite;

/// <summary>
/// The statement timeout of the migration unit now running on one connection, for the commands a provider's planner
/// creates itself on that connection (the runner sets its own commands' timeout directly). A provider that creates
/// commands from its connection reads it with <see cref="For"/>; a connection with no unit running has none.
/// </summary>
internal sealed class MigrationStatementTimeout : IDisposable
{
    private static readonly ConditionalWeakTable<DbConnection, StrongBox<int>> s_running = new();

    private readonly DbConnection _connection;

    private MigrationStatementTimeout(DbConnection connection) => _connection = connection;

    // No scope when the unit declared no statement timeout.
    internal static IDisposable? Enter(DbConnection connection, int? seconds)
    {
        if (seconds is not { } timeout) return null;
        s_running.AddOrUpdate(connection, new StrongBox<int>(timeout));
        return new MigrationStatementTimeout(connection);
    }

    internal static int? For(DbConnection connection) =>
        s_running.TryGetValue(connection, out var timeout) ? timeout.Value : null;

    public void Dispose() => s_running.Remove(_connection);
}
