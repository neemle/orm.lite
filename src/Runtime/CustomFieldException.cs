#nullable enable
using System;

namespace Neemle.OrmLite;

/// <summary>
/// Raised when a custom field cannot be read as the type asked for, or the stored column is no JSON object. It names
/// the field, the type that was asked for and the kind of JSON that is stored, so a mismatch is never a silent default.
/// </summary>
public sealed class CustomFieldException : InvalidOperationException
{
    public CustomFieldException(string field, string expected, string stored, string reason)
        : base(Describe(field, expected, stored, reason))
    {
        Field = field;
        Expected = expected;
        Stored = stored;
    }

    /// <summary>The name of the field (the column name when the stored column itself is wrong).</summary>
    public string Field { get; }

    /// <summary>The type that was asked for, as the documentation names it (int, decimal, Guid, ...).</summary>
    public string Expected { get; }

    /// <summary>The kind of JSON that is stored: absent, null, string, number, bool, array or object.</summary>
    public string Stored { get; }

    private static string Describe(string field, string expected, string stored, string reason) =>
        $"the custom field '{field}' cannot be read as {expected}: {reason} (stored: {stored}).";
}
