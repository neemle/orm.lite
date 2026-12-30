using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SqliteRules;

public sealed class SqliteProviderRulesTests
{
    [Theory(DisplayName = "an engine older than the minimum, or one whose version cannot be read, is refused by name")]
    [InlineData("3.53.2", false)]
    [InlineData("3.50.0", false)]
    [InlineData("2.9.9", false)]
    [InlineData("3.53.3", true)]
    [InlineData("3.53.4", true)]
    [InlineData("3.60.0", true)]
    [InlineData("not-a-version", false)]
    public void The_version_floor_is_exact(string found, bool accepted)
    {
        if (accepted)
        {
            SqliteVersionGuard.Require(found, SqliteProvider.MinimumVersion);
            return;
        }
        var refusal = Assert.Throws<NotSupportedException>(() => SqliteVersionGuard.Require(found, SqliteProvider.MinimumVersion));
        Assert.Contains(found, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("3.53.3", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the ignore-case function folds the whole Unicode range, honours wildcards and the escape, and passes NULL through")]
    [InlineData("Ї", "ї", true)]
    [InlineData("ЖАБА", "%жаб%", true)]
    [InlineData("Привіт", "п_ивіт", true)]
    [InlineData("Привіт", "п_віт", false)]
    [InlineData("ABC", "abc", true)]
    [InlineData("abc", "a%", true)]
    [InlineData("abc", "%", true)]
    [InlineData("", "%", true)]
    [InlineData("", "_", false)]
    [InlineData("a%c", "A\\%C", true)]
    [InlineData("abc", "A\\%C", false)]
    [InlineData("abcabd", "%ABD", true)]
    [InlineData("abcabd", "%ABC", false)]
    [InlineData("😀x", "_X", true)]
    public void Ignore_case_matching(string value, string pattern, bool expected)
    {
        Assert.Equal(expected ? 1L : 0L, SqliteFunctions.CaseFoldedLike(value, pattern, "\\"));
    }

    [Fact(DisplayName = "the ignore-case function returns NULL when the value or the pattern is NULL")]
    public void Ignore_case_null_is_null()
    {
        Assert.Null(SqliteFunctions.CaseFoldedLike(null, "a", "\\"));
        Assert.Null(SqliteFunctions.CaseFoldedLike("a", null, "\\"));
    }

    [Theory(DisplayName = "the codec encodes a guid, a timestamp and an offset, and passes every other value through")]
    [InlineData("guid")]
    [InlineData("utc")]
    [InlineData("unspecified")]
    [InlineData("offset")]
    public void The_codec_encodes(string kind)
    {
        var guid = Guid.Parse("ABCDEF01-2345-6789-ABCD-EF0123456789");
        var moment = new DateTime(2026, 1, 2, 3, 4, 5, 6, DateTimeKind.Utc).AddTicks(7);
        switch (kind)
        {
            case "guid": Assert.Equal("abcdef01-2345-6789-abcd-ef0123456789", SqliteValueCodec.Encode(guid)); break;
            case "utc": Assert.Equal("2026-01-02T03:04:05.0060007Z", SqliteValueCodec.Encode(moment)); break;
            case "unspecified": Assert.Equal("2026-01-02T03:04:05.0060007Z", SqliteValueCodec.Encode(DateTime.SpecifyKind(moment, DateTimeKind.Unspecified))); break;
            case "offset": Assert.Equal("2026-01-02T03:04:05.0060007Z", SqliteValueCodec.Encode(new DateTimeOffset(DateTime.SpecifyKind(moment.AddHours(2), DateTimeKind.Unspecified), TimeSpan.FromHours(2)))); break;
        }
        Assert.Equal("text", SqliteValueCodec.Encode("text"));
        Assert.Equal(5L, SqliteValueCodec.Encode(5L));
        Assert.Null(SqliteValueCodec.Encode(null));
    }

    [Theory(DisplayName = "a decimal is encoded as its invariant text with its scale kept, never as a double")]
    [InlineData("0")]
    [InlineData("1234.5678")]
    [InlineData("1.50")]
    [InlineData("-0.0000001")]
    [InlineData("12345678901234567890.1234567")]
    [InlineData("3.3333333333333333333333333333")]
    public void Decimals_are_encoded_as_text(string text)
    {
        var value = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(text, SqliteValueCodec.Encode(value));
    }

    [Fact(DisplayName = "an in-memory database has no gate key, a shared-cache one is keyed by name and a file by its full path")]
    public void Database_keys()
    {
        Assert.Null(SqliteDatabaseKey.Of("Data Source=:memory:"));
        Assert.Null(SqliteDatabaseKey.Of("Data Source=x;Mode=Memory"));
        Assert.Equal("memory:shared", SqliteDatabaseKey.Of("Data Source=shared;Mode=Memory;Cache=Shared"));
        var key = SqliteDatabaseKey.Of("Data Source=rel.db");
        Assert.Equal(SqliteDatabaseKey.Of("Data Source=" + Path.GetFullPath("rel.db")), key);
        Assert.True(Path.IsPathRooted(key));
        Assert.EndsWith("rel.db", key, StringComparison.OrdinalIgnoreCase);
    }
}
