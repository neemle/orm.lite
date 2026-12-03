#nullable enable
using System;
using System.Globalization;

namespace Neemle.OrmLite;

/// <summary>
/// The types a custom field can be compared and ordered as, and the kind each is read as (ORML-311). The dispatch is a
/// comparison of typeof only: no reflection, trim and AOT safe. One Nullable level is unwrapped, so
/// <c>Db.CustomField&lt;int&gt;</c> and <c>Db.CustomField&lt;int?&gt;</c> are the same read. The same function serves the
/// custom-field index (ORML-312), so a query and an index choose the read alike.
/// </summary>
internal static class CustomFieldKinds
{
    /// <summary>The comparable types, in the order the documentation lists them.</summary>
    internal static readonly string[] ComparableNames =
        ["string", "bool", "int", "long", "decimal", "double", "Guid", "DateOnly", "DateTimeOffset"];

    /// <summary>
    /// The writer grammar of ORML-310 for a DateTimeOffset ('O', or a whole-second moment), held to the ranges .NET reads
    /// (month, day, hour, minute, second, an offset within 14 hours). Both providers read an instant only from a text
    /// that matches it (PostgreSQL by this pattern, SQLite by the same one), so a text one reads as no instant is none
    /// on the other either. Written to be valid as a PostgreSQL regular expression and a .NET one alike.
    /// </summary>
    internal const string InstantPattern =
        "^[0-9]{4}-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])T([01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9]([.][0-9]{1,7})?"
        + "(Z|[+-]((0[0-9]|1[0-3]):[0-5][0-9]|14:00))$";

    /// <summary>The read kind of a comparable type; null for any other type.</summary>
    internal static CustomFieldKind? Of(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (t == typeof(string) || t == typeof(Guid) || t == typeof(DateOnly)) return CustomFieldKind.Text;
        if (t == typeof(int) || t == typeof(long) || t == typeof(decimal) || t == typeof(double))
            return CustomFieldKind.Number;
        if (t == typeof(bool)) return CustomFieldKind.Boolean;
        if (t == typeof(DateTimeOffset)) return CustomFieldKind.Instant;
        return null;
    }

    /// <summary>
    /// The canonical text of a value in the form ORML-310 stores (Text as is, Guid 'D' in lower case, DateOnly
    /// yyyy-MM-dd, bool true or false, numbers in invariant text, a moment in UTC as 'O'); null when the value is null.
    /// A value that is not of the compared type is a NotSupportedException and a double that is NaN or an infinity an
    /// ArgumentException, both naming the marker and raised before anything is executed.
    /// </summary>
    internal static string? Canonical(object? value, Type type, string marker)
    {
        if (value is null) return null;
        var t = Nullable.GetUnderlyingType(type) ?? type;
        var inv = CultureInfo.InvariantCulture;
        var text = value switch
        {
            string s when t == typeof(string) => s,
            Guid g when t == typeof(Guid) => g.ToString("D", inv),
            DateOnly d when t == typeof(DateOnly) => d.ToString("yyyy-MM-dd", inv),
            bool b when t == typeof(bool) => b ? "true" : "false",
            DateTimeOffset at when t == typeof(DateTimeOffset) => at.ToUniversalTime().ToString("O", inv),
            decimal m when t == typeof(decimal) => m.ToString(inv),
            int i when t == typeof(int) => i.ToString(inv),
            long l when t == typeof(long) => l.ToString(inv),
            double x when t == typeof(double) && double.IsFinite(x) => x.ToString("R", inv),
            double when t == typeof(double) => throw new ArgumentException(
                $"{marker} cannot compare with NaN or an infinity: JSON has no number for it. Nothing was executed.",
                "value"),
            _ => null,
        };
        return text ?? throw new NotSupportedException(
            $"{marker} compares {t.Name} values, and a {value.GetType().Name} value is not one. Nothing was executed.");
    }
}
