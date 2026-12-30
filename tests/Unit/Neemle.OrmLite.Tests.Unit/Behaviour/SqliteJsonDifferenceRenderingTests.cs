using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Behaviour;

public sealed class SqliteJsonDifferenceRenderingTests
{
    [Fact(DisplayName = "difference: exotic numeric spellings follow SQLite's reading, so a hexadecimal float and NaN read as no number, where PostgreSQL's double precision reads the first and numeric reads the second")]
    public void Exotic_spellings_are_not_numbers()
    {
        Assert.Null(SqliteJsonInput.Float8("0x1.8p3"));
        Assert.Null(SqliteJsonInput.Numeric("NaN"));
        Assert.Null(SqliteJsonInput.Float8("NaN"));
        Assert.Equal(double.PositiveInfinity, SqliteJsonInput.Numeric("Infinity"));
        Assert.Equal(11d, SqliteJsonInput.Float8("0xB"));
    }

    [Fact(DisplayName = "difference: an object built from a SQLite value takes the number, text or null its storage class says, so a boolean the host meant is a number, and an infinity is the text PostgreSQL also writes")]
    public void Object_values_follow_the_storage_class()
    {
        Assert.Equal("""{"k": 1}""", SqliteJsonFunctions.BuildObject("k", 1L));
        Assert.Equal("""{"k": "Infinity"}""", SqliteJsonFunctions.BuildObject("k", double.PositiveInfinity));
        Assert.Equal("""{"k": null}""", SqliteJsonFunctions.BuildObject("k", DBNull.Value));
        Assert.Throws<InvalidOperationException>(() => SqliteJsonFunctions.BuildObject("k", new byte[] { 1 }));
        Assert.Throws<ArgumentException>(() => SqliteJsonFunctions.BuildObject(null, 1L));
    }
}
