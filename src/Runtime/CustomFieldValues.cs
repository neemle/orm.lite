#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Neemle.JsonLite;

namespace Neemle.OrmLite;

/// <summary>
/// The eleven value types of a custom field and how each is written to and read from its JSON value (ORML-310). The
/// dispatch is a comparison of typeof(T) only: no reflection and no dynamic code, so it is trim and AOT safe. A type
/// outside the list is refused with a <see cref="CustomFieldException"/> at run time, and by ORMLITE059 at build time
/// where it is a compile-time type at a call.
/// </summary>
internal static class CustomFieldValues
{
    private static readonly string[] OffsetFormats =
        ["O", "yyyy'-'MM'-'dd'T'HH':'mm':'ssK", "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'FFFFFFFK"];

    /// <summary>The type names of the supported value types, in the order the documentation lists them.</summary>
    internal static readonly string[] SupportedNames =
    [
        "string", "bool", "int", "long", "decimal", "double", "Guid", "DateOnly", "DateTimeOffset",
        "IReadOnlyList<string>", "JsonLiteValue",
    ];

    internal static bool IsSupported<T>() =>
        typeof(T) == typeof(string) || typeof(T) == typeof(bool) || typeof(T) == typeof(int)
        || typeof(T) == typeof(long) || typeof(T) == typeof(decimal) || typeof(T) == typeof(double)
        || typeof(T) == typeof(Guid) || typeof(T) == typeof(DateOnly) || typeof(T) == typeof(DateTimeOffset)
        || typeof(T) == typeof(IReadOnlyList<string>) || typeof(T) == typeof(JsonLiteValue);

    internal static string TypeName<T>()
    {
        if (typeof(T) == typeof(string)) return "string";
        if (typeof(T) == typeof(bool)) return "bool";
        if (typeof(T) == typeof(int)) return "int";
        if (typeof(T) == typeof(long)) return "long";
        if (typeof(T) == typeof(decimal)) return "decimal";
        if (typeof(T) == typeof(double)) return "double";
        if (typeof(T) == typeof(Guid)) return "Guid";
        if (typeof(T) == typeof(DateOnly)) return "DateOnly";
        if (typeof(T) == typeof(DateTimeOffset)) return "DateTimeOffset";
        if (typeof(T) == typeof(IReadOnlyList<string>)) return "IReadOnlyList<string>";
        if (typeof(T) == typeof(JsonLiteValue)) return "JsonLiteValue";
        return typeof(T).Name;
    }

    internal static string KindName(JsonLiteKind kind) => kind switch
    {
        JsonLiteKind.Null => "null",
        JsonLiteKind.Bool => "bool",
        JsonLiteKind.Number => "number",
        JsonLiteKind.String => "string",
        JsonLiteKind.Array => "array",
        _ => "object",
    };

    internal static CustomFieldException Unsupported<T>(string field) => new(
        field, TypeName<T>(), "n/a",
        "the type is not one of the custom field value types (" + string.Join(", ", SupportedNames) + ")");

    /// <summary>
    /// Reads one stored value as T; false when it is another kind, does not fit T or is not in T's text form.
    /// </summary>
    internal static bool TryRead<T>(JsonLiteValue stored, [MaybeNullWhen(false)] out T value)
    {
        var boxed = Read<T>(stored);
        if (boxed is null)
        {
            value = default;
            return false;
        }
        value = (T)boxed;
        return true;
    }

    private static object? Read<T>(JsonLiteValue stored)
    {
        if (typeof(T) == typeof(JsonLiteValue)) return stored;
        if (typeof(T) == typeof(string)) return stored.TryGetString(out var text) ? text : null;
        if (typeof(T) == typeof(bool)) return stored.TryGetBool(out var flag) ? flag : null;
        if (typeof(T) == typeof(int)) return stored.TryGetInt32(out var i) ? i : null;
        if (typeof(T) == typeof(long)) return stored.TryGetInt64(out var l) ? l : null;
        if (typeof(T) == typeof(decimal)) return stored.TryGetDecimal(out var d) ? d : null;
        if (typeof(T) == typeof(double)) return stored.TryGetDouble(out var x) && double.IsFinite(x) ? x : null;
        if (typeof(T) == typeof(IReadOnlyList<string>)) return ReadList(stored);
        if (!stored.TryGetString(out var s)) return null;
        if (typeof(T) == typeof(Guid)) return Guid.TryParseExact(s, "D", out var guid) ? guid : null;
        if (typeof(T) == typeof(DateOnly))
            return DateOnly.TryParseExact(
                s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date : null;
        return HasOffset(s)
            && DateTimeOffset.TryParseExact(
                s, OffsetFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at : null;
    }

    // A moment with no offset would be read in the offset of the machine; a value without one is not a DateTimeOffset.
    private static bool HasOffset(string text) =>
        text.EndsWith('Z') || (text.Length > 6 && text[^6] is '+' or '-' && text[^3] == ':');

    private static object? ReadList(JsonLiteValue stored)
    {
        if (!stored.TryGetArray(out var items)) return null;
        var list = new string[items.Count];
        for (var i = 0; i < list.Length; i++)
            if (!items[i].TryGetString(out list[i]!)) return null;
        return Array.AsReadOnly(list);
    }

    /// <summary>
    /// The JSON value of a value to store, or null when the call removes the field: a null reference, a null
    /// JsonLiteValue.
    /// A double that is not finite, a list holding a null and a string JSON cannot carry are an ArgumentException.
    /// </summary>
    internal static JsonLiteValue? Write<T>(string name, T? value)
    {
        if (!IsSupported<T>()) throw Unsupported<T>(name);
        if (value is null) return null;
        var json = Encode(name, value);
        return json.IsNull ? null : json;
    }

    private static JsonLiteValue Encode<T>(string name, T value)
    {
        object boxed = value!;
        return boxed switch
        {
            JsonLiteValue json => json,
            string text => JsonLiteValue.String(text),
            bool flag => JsonLiteValue.Bool(flag),
            int i => JsonLiteValue.Number(i),
            long l => JsonLiteValue.Number(l),
            decimal d => JsonLiteValue.Number(d),
            double x => double.IsFinite(x)
                ? JsonLiteValue.Number(x)
                : throw new ArgumentException(
                    $"the custom field '{name}' holds NaN or an infinity, which JSON has no number for.",
                    nameof(value)),
            Guid guid => JsonLiteValue.String(guid.ToString("D", CultureInfo.InvariantCulture)),
            DateOnly date => JsonLiteValue.String(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            DateTimeOffset at => JsonLiteValue.String(at.ToString("O", CultureInfo.InvariantCulture)),
            _ => EncodeList(name, (IReadOnlyList<string>)boxed),
        };
    }

    private static JsonLiteValue EncodeList(string name, IReadOnlyList<string> list)
    {
        var items = new JsonLiteValue[list.Count];
        for (var i = 0; i < items.Length; i++)
            items[i] = list[i] is { } text
                ? JsonLiteValue.String(text)
                : throw new ArgumentException(
                    $"the custom field '{name}' is a list with a null at index {i}; a list holds strings.", "value");
        return JsonLiteValue.Array(items);
    }
}
