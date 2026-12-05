namespace Neemle.OrmLite;

/// <summary>
/// The one definition of text a SQL name or string literal cannot carry (ORML-367): a NUL, and half of a surrogate
/// pair. Both reach the engine as another text (the driver turns a lone surrogate into U+FFFD, a C string ends at a
/// NUL), so the text names a different object or holds a different value. The SQL writer refuses them on every route
/// that writes a name or a literal, and the typed DDL literals refuse them with the same words.
/// </summary>
internal static class TextDefects
{
    /// <summary>What keeps a text from being a SQL name or literal (NUL, lone surrogate), or null if none.</summary>
    internal static string? Of(string value) =>
        value.Contains('\0') ? "a NUL character (U+0000), which no SQL text literal can carry"
        : HasLoneSurrogate(value)
            ? "half of a surrogate pair (a lone surrogate), which is not valid text and has no SQL text literal"
        : null;

    internal static bool HasLoneSurrogate(string value) => LoneSurrogateAt(value) >= 0;

    /// <summary>The index of the first NUL or lone surrogate of the text, or -1 when it holds none.</summary>
    internal static int FirstDefectAt(string value)
    {
        var nul = value.IndexOf('\0');
        var half = LoneSurrogateAt(value);
        return nul < 0 ? half : half < 0 ? nul : Math.Min(nul, half);
    }

    private static int LoneSurrogateAt(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])) i++;
            else if (char.IsSurrogate(value[i])) return i;
        }
        return -1;
    }
}
