#nullable enable
using System;

namespace Neemle.OrmLite;

public sealed class RowVersionConflictException : Exception
{
    public RowVersionConflictException(string table)
        : base(table + ": the current version of the row was superseded by a concurrent write before this write could flip it; "
            + "nothing was written. Read the row again and retry.")
    {
        Table = table;
    }

    public string Table { get; }
}
