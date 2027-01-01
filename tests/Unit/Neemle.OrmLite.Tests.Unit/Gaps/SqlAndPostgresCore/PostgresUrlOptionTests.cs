using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresUrlOptionTests
{
    private static DbConnectionStringBuilder Built(string url) =>
        new() { ConnectionString = PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions { Url = url }) };

    private static string Refused(string url) =>
        Assert.Throws<InvalidOperationException>(
            () => PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions { Url = url })).Message;

    [Fact(DisplayName = "every part of a postgres URL lands on its own driver keyword, decoded")]
    public void A_full_url_is_mapped()
    {
        var user = $"{FreshCredential.New()}@{FreshCredential.New()}";
        var password = $"{FreshCredential.New()}:{FreshCredential.New()}";

        var built = Built($"  postgres://{Uri.EscapeDataString(user)}:{Uri.EscapeDataString(password)}"
            + "@db.example:6543/app%20db?sslmode=verify-full&schema=s1"
            + "&application_name=ap%20p&max_pool_size=7&min_pool_size=2&command_timeout=9  ");

        Assert.Equal("db.example", built["Host"]);
        Assert.Equal("6543", built["Port"]);
        Assert.Equal(user, built["Username"]);
        Assert.Equal(password, built["Password"]);
        Assert.Equal("app db", built["Database"]);
        Assert.Equal("VerifyFull", built["SSL Mode"]);
        Assert.Equal("s1", built["Search Path"]);
        Assert.Equal("ap p", built["Application Name"]);
        Assert.Equal("7", built["Maximum Pool Size"]);
        Assert.Equal("2", built["Minimum Pool Size"]);
        Assert.Equal("9", built["Command Timeout"]);
        Assert.Equal(11, built.Count);
    }

    [Theory(DisplayName = "a URL that names a host only sets the host only, with either scheme")]
    [InlineData("postgres")]
    [InlineData("postgresql")]
    public void A_bare_url_sets_the_host_only(string scheme)
    {
        var built = Built(scheme + "://db.example");

        Assert.Single(built.Keys.Cast<object>());
        Assert.Equal("db.example", built["Host"]);
    }

    [Fact(DisplayName = "an IPv6 host is given to the driver without its brackets")]
    public void An_ipv6_host_loses_its_brackets()
    {
        var built = Built("postgres://[::1]:5433/db");

        Assert.Equal("::1", built["Host"]);
        Assert.Equal("5433", built["Port"]);
        Assert.Equal("db", built["Database"]);
    }

    [Fact(DisplayName = "a user without a password and a password without a user are each set alone")]
    public void Credentials_are_split_at_the_first_colon()
    {
        var name = FreshCredential.New();
        var (head, middle, tail) = (FreshCredential.New(), FreshCredential.New(), FreshCredential.New());

        var user = Built($"postgres://{name}@h");
        var password = Built($"postgres://:{head}%3A{middle}:{tail}@h");

        Assert.Equal(name, user["Username"]);
        Assert.False(user.ContainsKey("Password"));
        Assert.False(password.ContainsKey("Username"));
        Assert.Equal($"{head}:{middle}:{tail}", password["Password"]);
    }

    [Fact(DisplayName = "a password keeps every colon after the first one, which ends the user name")]
    public void A_password_keeps_its_colons()
    {
        var name = FreshCredential.New();
        var (head, tail) = (FreshCredential.New(), FreshCredential.New());

        var built = Built($"postgres://{name}:{head}:{tail}@h");

        Assert.Equal(name, built["Username"]);
        Assert.Equal($"{head}:{tail}", built["Password"]);
    }

    [Theory(DisplayName = "an option name in another case is not a mapped option")]
    [InlineData("SSLMODE")]
    [InlineData("Schema")]
    public void Option_names_are_case_sensitive(string key) =>
        Assert.StartsWith(
            $"OrmLite:Url carries the query option '{key}', which is not mapped;",
            Refused($"postgres://h?{key}=disable"), StringComparison.Ordinal);

    [Theory(DisplayName = "the shape of the whole query is judged before any option: a later defect of shape wins")]
    [InlineData("sslmode=invalid&", "OrmLite:Url has an empty query option.")]
    [InlineData("unknown=1&a", "OrmLite:Url query option 'a' has no value.")]
    [InlineData("max_pool_size=0&a=1&a=2", "OrmLite:Url carries the query option 'a' twice.")]
    public void A_defect_of_shape_wins_over_a_defect_of_meaning(string query, string message) =>
        Assert.Equal(message, Refused("postgres://h?" + query));

    [Fact(DisplayName = "a URL without a host leaves the host to be refused by name")]
    public void A_url_without_a_host_needs_one() =>
        Assert.Equal("provider 'postgres' needs OrmLite:Host (or OrmLite:ConnectionString).", Refused("postgres:///db"));

    [Theory(DisplayName = "a text that is not a postgres URL is refused without being repeated")]
    [InlineData("{1}")]
    [InlineData("mysql://{0}:{1}@h/db")]
    [InlineData("postgres://{0}:{1}@h/db#part")]
    public void A_foreign_url_is_refused(string template)
    {
        var (user, secret) = (FreshCredential.New(), FreshCredential.New());

        var message = Refused(string.Format(template, user, secret));

        Assert.StartsWith("OrmLite:Url is not a postgres URL:", message, StringComparison.Ordinal);
        Assert.DoesNotContain(user, message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an @ in the database name is a cut password and is refused without being repeated")]
    public void An_at_sign_in_the_database_name_is_refused()
    {
        var (user, secret) = (FreshCredential.New(), FreshCredential.New());

        var message = Refused($"postgres://{user}:12/{secret}@h/db");

        Assert.StartsWith("OrmLite:Url has an @ in its database name;", message, StringComparison.Ordinal);
        Assert.DoesNotContain(user, message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a database name holds no slash, written or encoded")]
    [InlineData("postgres://h/a/b")]
    [InlineData("postgres://h/a%2Fb")]
    public void A_slash_in_the_database_name_is_refused(string url) =>
        Assert.Equal("OrmLite:Url names a database with a slash in it; give one database name.", Refused(url));

    [Theory(DisplayName = "each sslmode word sets its own driver mode")]
    [InlineData("disable", "Disable")]
    [InlineData("allow", "Allow")]
    [InlineData("prefer", "Prefer")]
    [InlineData("require", "Require")]
    [InlineData("verify-ca", "VerifyCA")]
    [InlineData("verify-full", "VerifyFull")]
    public void Sslmode_words_are_mapped(string word, string mode) =>
        Assert.Equal(mode, Built("postgres://h?sslmode=" + word)["SSL Mode"]);

    [Fact(DisplayName = "an sslmode that is no such word is refused with the words that are, not with the value")]
    public void An_unknown_sslmode_is_refused()
    {
        var secret = FreshCredential.New();

        var message = Refused($"postgres://h?sslmode={secret}");

        Assert.Equal(
            "OrmLite:Url query option 'sslmode' is not one of disable, allow, prefer, require, verify-ca, verify-full.",
            message);
    }

    [Fact(DisplayName = "a query option that is not mapped is refused by name with the mapped ones, never dropped")]
    public void An_unmapped_option_is_refused()
    {
        var message = Refused("postgres://h?sslrootcert=x");

        Assert.Equal(
            "OrmLite:Url carries the query option 'sslrootcert', which is not mapped; the options are "
            + "sslmode, schema, application_name, max_pool_size, min_pool_size, command_timeout.",
            message);
    }

    [Theory(DisplayName = "a number option takes a whole number no lower than its floor")]
    [InlineData("max_pool_size", "0", 1)]
    [InlineData("max_pool_size", "ten", 1)]
    [InlineData("min_pool_size", "-1", 0)]
    [InlineData("command_timeout", "-1", 0)]
    [InlineData("command_timeout", "1.5", 0)]
    public void A_number_below_its_floor_is_refused(string key, string value, int floor) =>
        Assert.Equal(
            $"OrmLite:Url query option '{key}' is not a whole number of at least {floor}.",
            Refused($"postgres://h?{key}={value}"));

    [Fact(DisplayName = "the floor of each number option is accepted")]
    public void The_floors_are_accepted()
    {
        var built = Built("postgres://h?max_pool_size=1&min_pool_size=0&command_timeout=0");

        Assert.Equal("1", built["Maximum Pool Size"]);
        Assert.Equal("0", built["Minimum Pool Size"]);
        Assert.Equal("0", built["Command Timeout"]);
    }

    [Fact(DisplayName = "a blank Url is no Url: the connection string is the base")]
    public void A_blank_url_is_ignored()
    {
        var built = new DbConnectionStringBuilder
        {
            ConnectionString = PostgresProviderFactory.ConnectionStringOf(
                new OrmLiteOptions { Url = "  ", ConnectionString = "Host=a;Database=one" }),
        };

        Assert.Equal("a", built["Host"]);
        Assert.Equal("one", built["Database"]);
    }

    [Fact(DisplayName = "the factory refuses a Url beside a discrete option")]
    public void The_factory_refuses_a_second_place()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => PostgresProviderFactory.ConnectionStringOf(
            new OrmLiteOptions { Url = "postgres://h/db", Database = "other" }));

        Assert.Equal(
            "OrmLite:Url cannot be combined with OrmLite:Database; give the database in one place.", refusal.Message);
    }
}
