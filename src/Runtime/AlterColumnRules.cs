using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// ORML-282: what a change of one column may ask for, checked once, in <see cref="DdlCompiler"/>, so every provider and
/// the renderer refuse the same way before any statement of any unit runs. A type change is accepted only when both
/// shipped providers convert the stored values by their standard cast and leave the same value behind; every other
/// pair is refused by name, never left to an engine-dependent result. No conversion text is accepted anywhere.
/// </summary>
internal static class AlterColumnRules
{
    internal static void Require(AlterColumn node)
    {
        var where = $"column '{node.Column}' of table '{node.Table}'";
        if (string.IsNullOrEmpty(node.Table) || string.IsNullOrEmpty(node.Column))
            throw new InvalidOperationException("a column change names a table and a column.");
        if (node.From is null && node.To is null && node.Default is null && !node.DropDefault && node.Nullable is null)
            throw new InvalidOperationException($"the change of {where} asks for nothing: it states no type, default or nullability change.");
        if ((node.From is null) != (node.To is null))
            throw new InvalidOperationException($"the change of {where} states only one side of the type change; state both the current and the new type.");
        if (node.Default is not null && node.DropDefault)
            throw new InvalidOperationException($"the change of {where} both sets and drops the default.");
        if (node.Default is not null) RequireDefault(node.Default, where);
        if (node.From is not { } from || node.To is not { } to) return;
        RequireWellFormed(from, where);
        RequireWellFormed(to, where);
        if (from == to)
            throw new InvalidOperationException($"the change of {where} states the same type {Name(from)} on both sides; there is nothing to change.");
        if (!Converts(from, to))
            throw new NotSupportedException(
                $"{where} cannot change from {Name(from)} to {Name(to)}: the two shipped providers do not store the same value for that conversion "
                + "(or one of them cannot perform it by its standard cast), so it is refused instead of giving an engine-dependent result. "
                + "Add a new column, copy the data with a checked conversion of your own, and drop the old one, or write the conversion for one provider with Raw.");
    }

    private static void RequireDefault(Node value, string where)
    {
        var allowed = value switch
        {
            StringLit or IntLit or BoolLit or ClockNow => true,
            Cast { Type: CastType.Json, Operand: StringLit } => true,
            BareLit bare => double.TryParse(bare.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out _) && bare.Text.All(c => !char.IsWhiteSpace(c)),
            _ => false,
        };
        if (!allowed)
            throw new InvalidOperationException(
                $"the default of {where} is a {value.Name}; a default is a typed literal, Defaults.Now or Defaults.EmptyDocument, never text of your own.");
    }

    private static void RequireWellFormed(TypeRef type, string where)
    {
        if (type.Kind != ColumnType.Decimal) return;
        if (type.Precision < 0 || type.Scale < 0 || type.Scale > type.Precision || (type.Precision == 0 && type.Scale != 0))
            throw new InvalidOperationException(
                $"{where} names the decimal type {Name(type)}; the precision is at least 0, the scale is 0 to the precision, and an unbounded decimal has scale 0.");
    }

    internal static bool Converts(TypeRef from, TypeRef to) => (from.Kind, to.Kind) switch
    {
        (ColumnType.Int32, ColumnType.Int64 or ColumnType.Double or ColumnType.Decimal or ColumnType.Text) => true,
        (ColumnType.Int64, ColumnType.Decimal or ColumnType.Text) => true,
        (ColumnType.Uuid, ColumnType.Text) => true,
        (ColumnType.Decimal, ColumnType.Decimal) => KeepsEveryFractionalDigit(from, to),
        _ => false,
    };

    private static bool KeepsEveryFractionalDigit(TypeRef from, TypeRef to) =>
        from.Precision == 0 ? to.Precision == 0 : to.Precision == 0 || to.Scale >= from.Scale;

    internal static string Name(TypeRef type) =>
        type.Kind == ColumnType.Decimal && type.Precision > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Decimal({type.Precision}, {type.Scale})")
            : type.Kind.ToString();
}
