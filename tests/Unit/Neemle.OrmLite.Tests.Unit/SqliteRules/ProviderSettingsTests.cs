using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SqliteRules;

public sealed class ProviderSettingsTests
{
    [Theory(DisplayName = "an option that does not apply to the sqlite provider is refused by name")]
    [InlineData("Host")]
    [InlineData("Port")]
    [InlineData("Database")]
    [InlineData("Username")]
    [InlineData("Password")]
    public void Foreign_options_are_refused_for_sqlite(string option)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = "x.db" };
        switch (option)
        {
            case "Host": options.Host = "h"; break;
            case "Port": options.Port = 1; break;
            case "Database": options.Database = "d"; break;
            case "Username": options.Username = "u"; break;
            case "Password": options.Password = "p"; break;
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => SqliteProviderFactory.ConnectionStringOf(options));

        Assert.Contains($"OrmLite:{option}", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the sqlite provider needs a path or a connection string, and refuses a timeout that would wait forever")]
    public void Sqlite_settings_are_validated()
    {
        Assert.Contains("OrmLite:Path", Assert.Throws<InvalidOperationException>(() => SqliteProviderFactory.ConnectionStringOf(new OrmLiteOptions())).Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => SqliteProviderFactory.ConnectionStringOf(new OrmLiteOptions { Path = "x.db", BusyTimeoutSeconds = 0 }));
        Assert.Throws<InvalidOperationException>(() => SqliteProviderFactory.ConnectionStringOf(new OrmLiteOptions { Path = "x.db", BusyTimeoutSeconds = -3 }));
    }
}
