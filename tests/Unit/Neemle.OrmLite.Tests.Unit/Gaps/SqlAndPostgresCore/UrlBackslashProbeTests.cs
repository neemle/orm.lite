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
    [InlineData("postgres:\t//{0}:12/{1}@h/../app")]
    [InlineData("postgres:/\t/{0}:12/{1}@h/../app")]
    [InlineData("postgres:\r\n//{0}:12/{1}@h/../app")]
    [InlineData("postgres: //{0}:12/{1}@h/../app")]
    [InlineData("postgres:\uFF0F\uFF0F{0}:12/{1}@h/../app")]
    [InlineData("postgres:\uFF3C\uFF3C{0}:12/{1}@h/../app")]
    [InlineData("postgres:%2F%2F{0}:12/{1}@h/../app")]
    [InlineData("postgres:%5C%5C{0}:12/{1}@h/../app")]
    [InlineData("\uFEFFpostgres:\\\\{0}:12/{1}@h/../app")]
    [InlineData("postgres://{0}:12\uFF0F{1}@h/../app")]
    [InlineData("postgres://{0}:12/{1}\uFF20h/../app")]
    [InlineData("postgres:a")]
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
