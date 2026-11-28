#nullable enable
using System;

namespace Neemle.OrmLite;

/// <summary>What the generated code of a single-table family throws for a value that names no declared variant.</summary>
public static class SingleTable
{
    public static InvalidOperationException Unknown(EntityDescriptor root, string? value)
    {
        ArgumentNullException.ThrowIfNull(root);
        return new InvalidOperationException(
            root.Table + "." + root.DiscriminatorColumn + ": '" + value + "' is no declared [Variant] of "
            + root.ClrType + ", so the row cannot be read or written as one of its variants.");
    }
}
