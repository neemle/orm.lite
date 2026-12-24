#nullable enable
using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Neemle.OrmLite;

/// <summary>
/// Turns the driver exception of a failed write into a <see cref="ConstraintViolationException"/>. Every statement the
/// library runs passes the Run extensions of the diagnostics, which await it through <see cref="Classified{T}"/>. The
/// choke point holds a DbCommand only, so the provider that reads a failure is bound to what the command came from: the
/// provider that compiled its <see cref="Statement"/> (<see cref="BindClassifier(DbCommand, Statement)"/>), or the
/// provider of the context that began the unit of work whose connection it runs on (<see cref="BindConnection"/>).
/// That provider, and no other, reads the failure. Nothing is shared between commands, contexts or tests, so the
/// order in which contexts are made decides nothing, and a command nobody bound keeps the driver's exception.
/// </summary>
internal static class ConstraintViolations
{
    private static readonly ConditionalWeakTable<DbCommand, ISqlProvider> s_bound = new();

    private static readonly ConditionalWeakTable<DbConnection, ISqlProvider> s_connections = new();

    /// <summary>Binds <paramref name="command"/> to the provider that compiled <paramref name="statement"/>, if any.</summary>
    internal static DbCommand BindClassifier(this DbCommand command, Statement statement)
    {
        BindClassifier(command, statement.Classifier);
        return command;
    }

    /// <summary>Binds <paramref name="command"/> to <paramref name="provider"/>, which may be null.</summary>
    internal static void BindClassifier(DbCommand command, ISqlProvider? provider)
    {
        if (provider is not null) s_bound.AddOrUpdate(command, provider);
        else if (s_bound.TryGetValue(command, out _)) s_bound.Remove(command);
    }

    /// <summary>
    /// Binds every statement run on <paramref name="connection"/> to <paramref name="provider"/>: a unit of work's
    /// connection, which its history, orphan and lock statements share without compiling each through this class.
    /// </summary>
    internal static void BindConnection(DbConnection connection, ISqlProvider provider) =>
        s_connections.AddOrUpdate(connection, provider);

    internal static void UnbindConnection(DbConnection connection) => s_connections.Remove(connection);

    internal static ISqlProvider? BoundTo(DbCommand command) =>
        s_bound.TryGetValue(command, out var provider) ? provider
        : DbCommandDiagnostics.ConnectionOf(command) is { } connection && s_connections.TryGetValue(connection, out var unit) ? unit
        : null;

    /// <summary>
    /// <paramref name="run"/> itself, unless it is a statement of kind Write whose command is bound to a provider: then
    /// its result, or, when the driver call fails with a driver exception that the provider classifies, the
    /// <see cref="ConstraintViolationException"/> instead. The driver call runs inside the translation, so a driver that
    /// throws before it returns a task is read like one that returns a faulted task. Anything else is rethrown as it
    /// is, and a read costs nothing extra.
    /// </summary>
    internal static Task<T> Translated<TState, T>(this DbCommand command, StatementKind kind, TState state,
        Func<TState, Task<T>> run) =>
        kind == StatementKind.Write && BoundTo(command) is { } provider ? Translate(state, run, provider) : run(state);

    private static async Task<T> Translate<TState, T>(TState state, Func<TState, Task<T>> run, ISqlProvider provider)
    {
        try
        {
            return await run(state);
        }
        catch (DbException error) when (Classify(provider, error) is { } violation)
        {
            throw violation;
        }
    }

    // Called from an exception filter, so a provider that throws while classifying makes the filter false and the
    // driver's exception goes on as it is.
    private static ConstraintViolationException? Classify(ISqlProvider provider, DbException error) =>
        error is ConstraintViolationException ? null : provider.ClassifyConstraintViolation(error);
}
