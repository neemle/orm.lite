namespace Neemle.OrmLite.Tests;

internal static class SqlName
{
    internal static string Quote(string identifier)
    {
        Refuse(identifier, nameof(identifier));
        return "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }

    internal static string Literal(string text)
    {
        Refuse(text, nameof(text));
        return "'" + text.Replace("'", "''") + "'";
    }

    private static void Refuse(string? value, string parameter)
    {
        ArgumentNullException.ThrowIfNull(value, parameter);
        if (value.Contains('\0'))
            throw new ArgumentException("A SQL name or literal cannot contain a NUL character.", parameter);
    }
}
