using Neemle.OrmLite.Postgres;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class UrlBackslashProbeTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("postgres:\\\\{0}:12/{1}@h/../app")]
    [InlineData("postgres:\\/{0}:12/{1}@h/../app")]
    [InlineData("postgres:/\\{0}:12/{1}@h/../app")]
    [InlineData("postgres:\\{0}:12/{1}@h/../app")]
    [InlineData("postgres:\\\\{0}:12\\{1}@h\\..\\app")]
    [InlineData("postgres:\\\\\\{0}:12/{1}@h/../app")]
    [InlineData("postgres:{0}:12/{1}@h/../app")]
    [InlineData("postgres:/{0}:12/{1}@h/../app")]
    [InlineData("postgres:///{0}:12/{1}@h/../app")]
    [InlineData("postgres:////{0}:12/{1}@h/../app")]
    public void Show(string template)
    {
        var (user, secret) = (FreshCredential.New(), FreshCredential.New());
        var url = string.Format(template, user, secret);
        var shown = string.Format(template, "USER", "SECRET");
        var parsed = Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? $"host=[{uri!.Host}] port={uri.Port} info=[{uri.UserInfo}] path=[{uri.AbsolutePath}]"
            : "refused by System.Uri";
        string outcome;
        try
        {
            outcome = "ACCEPTED " + PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions { Url = url });
        }
        catch (InvalidOperationException refusal)
        {
            outcome = "REFUSED " + refusal.Message;
        }

        output.WriteLine($"PROBE {shown} | {parsed} | {outcome}"
            .Replace(user, "USER", StringComparison.OrdinalIgnoreCase)
            .Replace(secret, "SECRET", StringComparison.OrdinalIgnoreCase));
    }
}
