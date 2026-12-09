namespace Neemle.OrmLite;

internal static class LabelWords
{
    private static readonly string[] Contained =
    [
        "password", "passwd", "pwd", "passphrase", "secret", "token", "apikey", "accesskey", "privatekey",
        "authorization", "credential", "cookie", "sessionid",
    ];

    private static readonly string[] Exact = ["pass", "pw", "psw", "pin", "otp", "auth", "jwt", "bearer"];

    internal static bool Mentions(ReadOnlySpan<char> label)
    {
        Span<char> folded = stackalloc char[label.Length];
        var separated = Fold(label, folded, out var length, out var camel);
        var whole = folded[..length];
        return ContainsAny(whole) || EqualsAny(whole) || EqualsAny(whole[separated..]) || EqualsAny(whole[camel..]);
    }

    // separated: start of the last segment cut at ' ' '_' '-' '.'; camel: start of the last segment cut there and
    // at a camelCase boundary (an upper after a lower or digit, or the last upper of an acronym before a lower).
    private static int Fold(ReadOnlySpan<char> label, Span<char> folded, out int length, out int camel)
    {
        length = 0;
        var separated = 0;
        camel = 0;
        for (var i = 0; i < label.Length; i++)
        {
            var c = label[i];
            if (c is ' ' or '_' or '-' or '.')
            {
                separated = camel = length;
                continue;
            }
            if (i > 0 && char.IsUpper(c) && StartsCamelSegment(label, i)) camel = length;
            folded[length++] = char.ToLowerInvariant(c);
        }
        return separated;
    }

    private static bool StartsCamelSegment(ReadOnlySpan<char> label, int i)
    {
        var previous = label[i - 1];
        if (char.IsLower(previous) || char.IsDigit(previous)) return true;
        return char.IsUpper(previous) && i + 1 < label.Length && char.IsLower(label[i + 1]);
    }

    private static bool ContainsAny(ReadOnlySpan<char> folded)
    {
        foreach (var word in Contained)
            if (folded.IndexOf(word, StringComparison.Ordinal) >= 0) return true;
        return false;
    }

    private static bool EqualsAny(ReadOnlySpan<char> folded)
    {
        foreach (var word in Exact)
            if (MemoryExtensions.Equals(folded, word, StringComparison.Ordinal)) return true;
        return false;
    }
}
