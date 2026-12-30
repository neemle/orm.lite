using System.Security.Cryptography;

namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

internal static class GeneratedCredentials
{
    public static readonly string User = Next();

    public static readonly string Password = Next();

    public static readonly string Tail = Next();

    public static string Fill(string template) => template
        .Replace("{user}", User, StringComparison.Ordinal)
        .Replace("{password}", Password, StringComparison.Ordinal)
        .Replace("{tail}", Tail, StringComparison.Ordinal);

    private static string Next() => RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz", 6);
}
