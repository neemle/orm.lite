namespace Neemle.OrmLite;

// ORML-286: SQLite folds the case of ASCII letters in an identifier and of nothing else, so a name is the same name only when
// it matches under that fold; the invariant or ordinal ignore-case comparisons of .NET also fold other letters. The neutral
// API compares the constraint names of one table this way so that a table valid on one provider is valid on both.
internal static class AsciiNames
{
    internal static bool Same(string left, string right)
    {
        if (left.Length != right.Length) return false;
        for (var i = 0; i < left.Length; i++)
            if (left[i] != right[i] && Fold(left[i]) != Fold(right[i])) return false;
        return true;
    }

    private static char Fold(char c) => c is >= 'A' and <= 'Z' ? (char)(c + ('a' - 'A')) : c;
}
