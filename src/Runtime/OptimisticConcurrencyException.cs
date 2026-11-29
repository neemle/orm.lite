#nullable enable
using System;

namespace Neemle.OrmLite;

/// <summary>
/// A generated update or delete of a versioned entity matched no row: the row was changed (its version moved on) or
/// removed since the entity was read. Nothing was written. Read the row again and decide what to do.
/// </summary>
public sealed class OptimisticConcurrencyException : Exception
{
    public OptimisticConcurrencyException(string entity)
        : base(entity + ": no row matched the key and the version this entity carries; it was changed or removed since it "
            + "was read, and nothing was written.")
    {
        Entity = entity;
    }

    /// <summary>The CLR type name of the entity.</summary>
    public string Entity { get; }
}
