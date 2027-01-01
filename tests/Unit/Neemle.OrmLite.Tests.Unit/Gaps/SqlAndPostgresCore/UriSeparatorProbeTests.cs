using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class UriSeparatorProbeTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("postgres://user:12\\tail@db.example/app")]
    [InlineData("postgres://user:12\\tail@db.example/../app")]
    [InlineData("postgres://db.example\\app")]
    [InlineData("postgres://h/a\\..\\b")]
    [InlineData("postgres://user:12/tail@db.example/%2E%2E/app")]
    [InlineData("postgres://user:12/tail@db.example/../app")]
    [InlineData("postgres:app")]
    public void Show(string url)
    {
        var read = Uri.TryCreate(url, UriKind.Absolute, out var uri);

        output.WriteLine(read
            ? $"PROBE {url} host=[{uri!.Host}] port={uri.Port} user=[{uri.UserInfo}] path=[{uri.AbsolutePath}]"
            : $"PROBE {url} refused by System.Uri");
    }
}
