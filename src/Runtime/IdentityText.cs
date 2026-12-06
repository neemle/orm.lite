namespace Neemle.OrmLite;

// ORML-353 (D3), ORML-435 (F1): identity text is built by joining free text (a column, a collation, a JSON key, a
// filter value, a table or index name) between separators, and it names the reconcile migration through the
// index-set hash. A part is written with the characters that carry the structure around it escaped, a backslash
// before each, so no part can close itself and read as the next one: two different declarations never share an
// identity text. A part without any of those characters is written as it always was, so no identity that could
// not be forged changes. The backslash is always among the escaped characters, so the escape cannot be forged
// either.
internal static class IdentityText
{
    // The characters a term or a condition is built from: its parts are joined by a colon, its terms by a comma and
    // the parts of the index by a bar.
    internal const string TermStructure = ":,|";

    // The characters the outer identity of an index is built from; a colon is no structure there, so a table name that
    // holds one keeps its hash.
    internal const string OuterStructure = ",|";

    internal static string Escaped(string? part, string structure)
    {
        if (string.IsNullOrEmpty(part)) return "";
        var text = new System.Text.StringBuilder(part.Length + 4);
        foreach (var c in part)
        {
            if (c == '\\' || structure.Contains(c, StringComparison.Ordinal)) text.Append('\\');
            text.Append(c);
        }
        return text.ToString();
    }
}
