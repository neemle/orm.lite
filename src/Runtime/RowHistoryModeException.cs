#nullable enable
using System;

namespace Neemle.OrmLite;

public enum RowHistoryRefusal
{
    Disabled,
    NotAvailable,
}

public sealed class RowHistoryModeException(string table, RowHistoryMode mode, RowHistoryRefusal reason, string operation)
    : InvalidOperationException(Describe(table, mode, reason, operation))
{
    public string Table { get; } = table;

    public RowHistoryMode Mode { get; } = mode;

    public RowHistoryRefusal Reason { get; } = reason;

    private static string Describe(string table, RowHistoryMode mode, RowHistoryRefusal reason, string operation) =>
        reason == RowHistoryRefusal.Disabled
            ? $"{operation} is refused for {table}: its row history mode is {mode}, which keeps no history; nothing was executed."
            : $"{operation} is refused for {table}: it is not available for a table in the row history mode {mode}; nothing was executed.";
}
