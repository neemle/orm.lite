namespace Neemle.OrmLite.Sql;

// What the two URL parsers share: the query as ordered, decoded pairs, and the refusal of a URL beside any other way
// to say where the database is. Nothing is dropped: an empty segment, a key without a value and a repeated key are
// refused by the key's name, so the caller never sees a half-read query. A key reaches a message only when it is a
// plain name, and a query that holds an '@' is refused before any key is read: an unescaped '?' in a user or a
// password after a port-shaped number makes the rest of the userinfo read as the query, and that rest always still
// holds the '@' that ends the userinfo, so no part of a credential can be echoed as a key.
internal static class UrlSettings
{
    private const int LongestKey = 64;

    internal static IEnumerable<(string Key, string Value)> Pairs(string query, string option)
    {
        if (query.Contains('@', StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"{option} has an @ in its query; a user or password containing ? or @ must be percent-encoded "
                + "(%3F, %40), as must an @ in a query value.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var read = new List<(string Key, string Value)>();
        if (query.Length <= 1) yield break;
        foreach (var segment in query[1..].Split('&'))
        {
            var equals = segment.IndexOf('=', StringComparison.Ordinal);
            var key = Uri.UnescapeDataString(equals < 0 ? segment : segment[..equals]);
            var value = equals < 0 ? "" : Uri.UnescapeDataString(segment[(equals + 1)..]);
            if (key.Length == 0)
                throw new InvalidOperationException($"{option} has an empty query option.");
            if (!IsPlainName(key))
                throw new InvalidOperationException($"{option} has a query option that is not a plain name.");
            if (value.Length == 0)
                throw new InvalidOperationException($"{option} query option '{key}' has no value.");
            if (!seen.Add(key))
                throw new InvalidOperationException($"{option} carries the query option '{key}' twice.");
            read.Add((key, value));
        }
        foreach (var pair in read) yield return pair;
    }

    private static bool IsPlainName(string key) =>
        key.Length <= LongestKey && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');

    // A Url is the whole connection: beside the connection string or any discrete option it is refused, naming both.
    internal static void RefuseBeside(OrmLiteOptions options)
    {
        var connectionString = string.IsNullOrWhiteSpace(options.ConnectionString) ? null : options.ConnectionString;
        (string Name, object? Value)[] others =
        [
            (nameof(options.ConnectionString), connectionString), (nameof(options.Path), options.Path),
            (nameof(options.Host), options.Host), (nameof(options.Port), options.Port),
            (nameof(options.Database), options.Database), (nameof(options.Username), options.Username),
            (nameof(options.Password), options.Password),
        ];
        foreach (var (name, value) in others)
            if (value is not null)
                throw new InvalidOperationException(
                    $"OrmLite:Url cannot be combined with OrmLite:{name}; give the database in one place.");
    }
}
