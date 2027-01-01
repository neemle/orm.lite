using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class UrlSettingsTests
{
    private const string Option = "OrmLite:Url";

    private static List<(string Key, string Value)> Read(string query) => UrlSettings.Pairs(query, Option).ToList();

    [Fact(DisplayName = "a URL query is read as decoded pairs in the order written, with every character of a plain name")]
    public void Pairs_are_decoded_in_order()
    {
        var pairs = Read("?zeta=1&b.c=x%20y&D-e_9=%3D%26&a=2");

        Assert.Equal([("zeta", "1"), ("b.c", "x y"), ("D-e_9", "=&"), ("a", "2")], pairs);
    }

    [Theory(DisplayName = "no query and a bare question mark carry no option")]
    [InlineData("")]
    [InlineData("?")]
    public void An_empty_query_has_no_pairs(string query) => Assert.Empty(Read(query));

    [Theory(DisplayName = "a half-written query is refused by its defect, never read in part")]
    [InlineData("?&a=1", "OrmLite:Url has an empty query option.")]
    [InlineData("?a=1&", "OrmLite:Url has an empty query option.")]
    [InlineData("?=v", "OrmLite:Url has an empty query option.")]
    [InlineData("?a", "OrmLite:Url query option 'a' has no value.")]
    [InlineData("?a=", "OrmLite:Url query option 'a' has no value.")]
    [InlineData("?a=1&a=2", "OrmLite:Url carries the query option 'a' twice.")]
    public void A_defective_query_is_refused(string query, string message) =>
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => Read(query)).Message);

    [Fact(DisplayName = "option names that differ only in case are two options")]
    public void Keys_are_case_sensitive() => Assert.Equal([("a", "1"), ("A", "2")], Read("?a=1&A=2"));

    [Theory(DisplayName = "a key that is not a plain name is refused without being repeated in the message")]
    [InlineData("?a%20b=1")]
    [InlineData("?a~b=1")]
    [InlineData("?%C3%A9=1")]
    [InlineData("?a%27b=1")]
    public void A_key_that_is_not_a_plain_name_is_not_echoed(string query)
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => Read(query));

        Assert.Equal("OrmLite:Url has a query option that is not a plain name.", refusal.Message);
    }

    [Fact(DisplayName = "a key of 64 characters is a plain name and a key of 65 is not")]
    public void The_longest_key_is_64_characters()
    {
        var longest = new string('k', 64);

        Assert.Equal([(longest, "1")], Read("?" + longest + "=1"));
        var refusal = Assert.Throws<InvalidOperationException>(() => Read("?" + longest + "k=1"));
        Assert.Equal("OrmLite:Url has a query option that is not a plain name.", refusal.Message);
    }

    [Theory(DisplayName = "a query that holds an @ is refused before any key is read, so no part of a credential is echoed")]
    [InlineData("?{0}@host=1")]
    [InlineData("?a=1&pw={0}@host")]
    [InlineData("?&pw={0}@host")]
    [InlineData("?a&pw={0}@host")]
    public void An_at_sign_in_the_query_is_refused_first(string template)
    {
        var secret = FreshCredential.New();

        var refusal = Assert.Throws<InvalidOperationException>(() => Read(string.Format(template, secret)));

        Assert.StartsWith("OrmLite:Url has an @ in its query;", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a Url beside any other way to say where the database is, is refused naming both")]
    [InlineData("ConnectionString")]
    [InlineData("Path")]
    [InlineData("Host")]
    [InlineData("Port")]
    [InlineData("Database")]
    [InlineData("Username")]
    [InlineData("Password")]
    public void A_url_stands_alone(string option)
    {
        var options = new OrmLiteOptions { Url = "postgres://h/db" };
        switch (option)
        {
            case "ConnectionString": options.ConnectionString = "Host=a"; break;
            case "Path": options.Path = "x.db"; break;
            case "Host": options.Host = "a"; break;
            case "Port": options.Port = 1; break;
            case "Database": options.Database = "d"; break;
            case "Username": options.Username = FreshCredential.New(); break;
            case "Password": options.Password = FreshCredential.New(); break;
            default: throw new ArgumentOutOfRangeException(nameof(option), option, null);
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => UrlSettings.RefuseBeside(options));

        Assert.Equal($"OrmLite:Url cannot be combined with OrmLite:{option}; give the database in one place.", refusal.Message);
    }

    [Fact(DisplayName = "a blank connection string and the options that do not say where the database is stand beside a Url")]
    public void A_blank_connection_string_is_no_second_place()
    {
        var options = new OrmLiteOptions
        {
            Url = "postgres://h/db", ConnectionString = "   ", Pooling = false, ApplicationName = "app",
        };

        Assert.Null(Record.Exception(() => UrlSettings.RefuseBeside(options)));
    }
}
