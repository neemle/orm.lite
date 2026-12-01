using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// ORML-282: the changes of one <see cref="MigrationBuilder.AlterColumn"/> call, recorded one slot per facet (type,
/// default, nullability): a second write to a facet is refused, so a contradiction cannot be recorded. No member
/// takes statement text.
/// </summary>
public sealed class ColumnAlteration
{
    private TypeRef? _from;
    private TypeRef? _to;
    private Node? _default;
    private bool _dropDefault;
    private bool? _nullable;

    internal ColumnAlteration()
    {
    }

    internal bool HasChange => _to is not null || _default is not null || _dropDefault || _nullable is not null;

    /// <summary>The column holds <paramref name="from"/> now and becomes <paramref name="to"/>. Only conversions both providers perform to one stored value are accepted; the rest are refused by name when the migration is checked.</summary>
    public ColumnAlteration ChangeType(ColumnType from, ColumnType to) => ChangeType(new TypeRef(from), new TypeRef(to));

    /// <summary>As <see cref="ChangeType(ColumnType, ColumnType)"/>, with a decimal precision and scale: <c>new TypeRef(ColumnType.Decimal, 12, 2)</c>.</summary>
    public ColumnAlteration ChangeType(TypeRef from, TypeRef to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        Once(_to is not null, "type");
        if (from == to) throw new ArgumentException("the column's type is the same on both sides; there is nothing to change.", nameof(to));
        _from = from;
        _to = to;
        return this;
    }

    /// <summary>Sets the default to a typed literal (text, number, flag, Guid, date or time, enum).</summary>
    public ColumnAlteration SetDefault(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return SetDefaultNode(DdlLiterals.Of(value));
    }

    /// <summary>Sets the default to a <see cref="Defaults"/> node; any other node is refused, so no text of the caller enters.</summary>
    public ColumnAlteration SetDefault(Node value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var allowed = value is StringLit or IntLit or BoolLit or ClockNow || value is Cast { Type: CastType.Json, Operand: StringLit };
        if (!allowed)
            throw new ArgumentException($"a default is a typed literal, Defaults.Now or Defaults.EmptyDocument; a {value.Name} is refused.", nameof(value));
        return SetDefaultNode(value);
    }

    public ColumnAlteration DropDefault()
    {
        Once(_default is not null || _dropDefault, "default");
        _dropDefault = true;
        return this;
    }

    public ColumnAlteration SetNotNull() => Nullability(false);

    public ColumnAlteration DropNotNull() => Nullability(true);

    internal AlterColumn ToNode(string table, string column) =>
        new(table, column, _from, _to, _default, _dropDefault, _nullable);

    private ColumnAlteration SetDefaultNode(Node value)
    {
        Once(_default is not null || _dropDefault, "default");
        _default = value;
        return this;
    }

    private ColumnAlteration Nullability(bool nullable)
    {
        Once(_nullable is not null, "nullability");
        _nullable = nullable;
        return this;
    }

    private static void Once(bool already, string facet)
    {
        if (already) throw new InvalidOperationException($"the {facet} of the column is stated twice in one change; state each facet once.");
    }
}
