using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresProviderSessionTests
{
    [Theory(DisplayName = "the server version is asked once and a server of major 16 or newer is accepted")]
    [InlineData("160000")]
    [InlineData("170000")]
    [InlineData("180001")]
    [InlineData("190000")]
    public async Task A_new_enough_server_is_accepted(string version)
    {
        var database = new FakeDatabase().Answer(version);

        await PostgresServerVersion.RequireAsync(new FakeConnection(database), CancellationToken.None);

        var asked = Assert.Single(database.Executed);
        Assert.Equal("SELECT current_setting('server_version_num')", asked.Text);
        Assert.Empty(asked.Values);
    }

    [Theory(DisplayName = "a server older than 16 is refused with the version it reports")]
    [InlineData("150009", "PostgreSQL 15.9 is older than the minimum 16")]
    [InlineData("90624", "PostgreSQL 9.6.24 is older than the minimum 16")]
    public async Task An_old_server_is_refused(string version, string message)
    {
        var database = new FakeDatabase().Answer(version);

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(
            () => PostgresServerVersion.RequireAsync(new FakeConnection(database), CancellationToken.None));

        Assert.StartsWith(message, refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a migration unit sets only the timeouts it declares, locally, inside its own transaction")]
    [InlineData(null, null, null)]
    [InlineData(250, null, "lock_timeout=250ms/30")]
    [InlineData(null, 1500, "statement_timeout=1500ms/2")]
    [InlineData(250, 1500, "lock_timeout=250ms/2;statement_timeout=1500ms/2")]
    public async Task A_migration_unit_sets_its_timeouts(int? lockMilliseconds, int? statementMilliseconds, string? expected)
    {
        var options = new MigrationOptions(Span(lockMilliseconds), Span(statementMilliseconds));
        var connection = new RecordingConnection();
        using var source = new ConnectionStringSource("Host=h");

        var unit = await PostgresProvider.Instance.BeginMigrationUnitAsync(connection, source, options);

        Assert.Same(connection, unit.Transaction.Connection);
        Assert.Null(unit.Release);
        Assert.Equal(connection.Commands, connection.Executed.Select(c => c.Command));
        Assert.All(connection.Executed, command =>
        {
            Assert.Equal("SELECT set_config(@n, @v, true)", command.Text);
            Assert.Same(unit.Transaction, command.Transaction);
            Assert.Equal(["n", "v"], command.Parameters.Select(p => p.Name));
        });
        var sent = connection.Executed.Select(c => $"{c.Parameters[0].Value}={c.Parameters[1].Value}/{c.Timeout}");
        Assert.Equal(expected ?? "", string.Join(';', sent));
    }

    [Theory(DisplayName = "a data source whose pooled sessions would keep or share state is refused by the setting's name")]
    [InlineData("Host=h;No Reset On Close=true", "No Reset On Close")]
    [InlineData("Host=h;NoResetOnClose=yes", "No Reset On Close")]
    [InlineData("Host=h;no_reset_on_close=1", "No Reset On Close")]
    [InlineData("Host=h;Multiplexing=true", "Multiplexing")]
    [InlineData("Host=h;multiplexing= On ", "Multiplexing")]
    public void A_state_keeping_source_is_refused(string connectionString, string setting)
    {
        using var source = new ConnectionStringSource(connectionString);

        var refusal = Assert.Throws<InvalidOperationException>(
            () => PostgresProvider.Instance.ValidateDataSource("request", source));

        Assert.StartsWith(
            $"GatedDataSource refuses the request data source: its connection string sets {setting},",
            refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a setting that is absent or switched off in any spelling is accepted")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a connection string")]
    [InlineData("Host=h")]
    [InlineData("Host=h;No Reset On Close=false")]
    [InlineData("Host=h;No Reset On Close=no")]
    [InlineData("Host=h;No Reset On Close=off")]
    [InlineData("Host=h;No Reset On Close=0")]
    [InlineData("Host=h;Multiplexing=False")]
    public void A_clean_source_is_accepted(string connectionString)
    {
        using var source = new ConnectionStringSource(connectionString);

        Assert.Null(Record.Exception(() => PostgresProvider.Instance.ValidateDataSource("request", source)));
    }

    [Theory(DisplayName = "the database key is the lower-cased host, the port and the database the session would reach")]
    [InlineData("Host=DB.Example;Port=6000;Database=app;Username={0};Password={1}", "10:db.example:6000/app")]
    [InlineData("Host=h;Database=app", "1:h:5432/app")]
    [InlineData("Host=h;Username={0}", "1:h:5432/{0}")]
    [InlineData("Database=app", null)]
    [InlineData("not a connection string", null)]
    [InlineData("Host=h;Port=abc", null)]
    public void The_database_key(string template, string? expected)
    {
        var (user, password) = (FreshCredential.New(), FreshCredential.New());
        using var source = new ConnectionStringSource(string.Format(template, user, password));

        var key = PostgresProvider.Instance.DatabaseKeyOf(source);

        Assert.Equal(expected is null ? null : string.Format(expected, user), key);
    }

    [Fact(DisplayName = "a source that names neither database nor user is keyed on a mark no database name can be")]
    public void The_database_key_of_the_process_identity()
    {
        using var source = new ConnectionStringSource("Host=h");

        var key = PostgresProvider.Instance.DatabaseKeyOf(source);

        Assert.Equal("1:h:5432/\0", key);
    }

    private static TimeSpan? Span(int? milliseconds) =>
        milliseconds is { } value ? TimeSpan.FromMilliseconds(value) : null;
}
