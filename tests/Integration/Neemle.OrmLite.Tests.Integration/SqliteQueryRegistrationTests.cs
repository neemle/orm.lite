using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class SqliteQueryRegistrationTests(SqliteDatabase database) : IClassFixture<SqliteDatabase>
{
    private sealed class NeverRegistered
    {
        public long Id { get; set; }
    }

    [Fact(DisplayName = "ORML-369 a query of a type with no registration is refused by name")]
    public void An_unregistered_type_is_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => new Query<NeverRegistered>(database.Context, static _ => new NeverRegistered()));

        Assert.Equal("No ORM metadata registered for " + typeof(NeverRegistered).FullName, error.Message);
    }
}
