#nullable enable
using System;

namespace Neemle.OrmLite;

/// <summary>
/// The grammar of a custom field name, [A-Za-z_][A-Za-z0-9_]{0,62}: ASCII, case-sensitive, at most 63 characters. One
/// function checks it and every entry that takes a name calls it before anything else happens (the bag's members,
/// SetCustomField and RemoveCustomField). A name is only a JSON key, never an identifier, so no identifier rule
/// applies.
/// </summary>
internal static class CustomFieldNames
{
    internal const int MaxLength = 63;

    internal const string Grammar = "[A-Za-z_][A-Za-z0-9_]{0,62}";

    internal static string Require(string? name, string parameter = "name")
    {
        if (name is null)
            throw new ArgumentNullException(parameter, "a custom field name is required: " + Grammar + ".");
        if (!IsValid(name))
            throw new ArgumentException(
                $"the custom field name '{Shown(name)}' is not valid: a name matches {Grammar} (an ASCII letter or an "
                + "underscore, then ASCII letters, digits and underscores, at most 63 characters in all).",
                parameter);
        return name;
    }

    internal static bool IsValid(string name)
    {
        if (name.Length is 0 or > MaxLength) return false;
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            var letter = c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_';
            if (!letter && !(i > 0 && c is >= '0' and <= '9')) return false;
        }
        return true;
    }

    // A bad name is echoed cut short and without control characters: it is caller text that reaches an exception
    // message.
    private static string Shown(string name)
    {
        var cut = name.Length > 70 ? name[..70] + "..." : name;
        return string.Create(cut.Length, cut, static (span, text) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = char.IsControl(text[i]) ? '?' : text[i];
        });
    }
}
