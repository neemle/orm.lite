#nullable enable
using System;
using Neemle.OrmLite.Nodes;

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

    /// <summary>
    /// The filter `kind = 'value'` of a [Variant] entity, as a literal (a declared constant takes no parameter slot), or
    /// null for every other entity. <paramref name="owner"/> qualifies the column where the statement needs it.
    /// </summary>
    internal static Node? Filter(EntityDescriptor? descriptor, Node? owner = null) =>
        descriptor is { DiscriminatorValue: { } value }
            ? new Compare(CompareOp.Equal, new ColumnRef(descriptor.DiscriminatorColumn!, owner), new StringLit(value))
            : null;

    /// <summary>
    /// The discriminator column of a family member with its value (null for the root, whose rows each carry their own
    /// variant's), or null for an entity outside a family.
    /// </summary>
    internal static (string Column, string? Value)? Kind(EntityDescriptor? descriptor) =>
        descriptor is { DiscriminatorColumn: { } column } ? (column, descriptor.DiscriminatorValue) : null;
}
