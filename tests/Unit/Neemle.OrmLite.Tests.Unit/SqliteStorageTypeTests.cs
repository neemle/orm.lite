using System.Reflection;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// The SQLite schema-diff reader turns the declared type of a column (as PRAGMA table_info reports it, which is what the
// SQLite serializer wrote) into a storage type. The mapping is a pure function of that string; the Unit tier calls it
// directly, with no driver and no connection. The Sqlite assembly grants no internals to this project (it reaches the
// library through its public API only), so the function is reached by reflection.
public sealed class SqliteStorageTypeTests
{
    private static SchemaFact<SchemaStorageType> Parse(string declared)
    {
        var types = typeof(SqliteProvider).Assembly.GetType("Neemle.OrmLite.Sqlite.SqliteSchemaTypes", throwOnError: true)!;
        var parse = types.GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (SchemaFact<SchemaStorageType>)parse.Invoke(null, [declared])!;
    }

    [Theory(DisplayName = "every type the SQLite serializer writes is a known storage type, a bool column as boolean (QA F2)")]
    [InlineData("text", "text")]
    [InlineData("integer", "integer")]
    [InlineData("real", "real")]
    [InlineData("boolean", "boolean")]
    [InlineData("BOOLEAN", "boolean")]
    public void A_written_type_is_known(string declared, string storage)
    {
        var fact = Parse(declared);

        Assert.Equal(SchemaKnowledge.Known, fact.Knowledge);
        Assert.Equal(new SchemaStorageType(storage, null, null), fact.GetKnown());
    }

    [Fact(DisplayName = "a declared type the serializer never writes stays unsupported")]
    public void Another_type_is_unsupported()
    {
        var fact = Parse("varchar(20)");

        Assert.Equal(SchemaKnowledge.Unsupported, fact.Knowledge);
        Assert.Equal("native-type-grammar", fact.Reason);
    }
}
