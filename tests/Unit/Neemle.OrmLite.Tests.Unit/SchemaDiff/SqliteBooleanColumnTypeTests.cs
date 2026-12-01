using Types = global::Neemle.OrmLite.Sqlite.SqliteSchemaTypes;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary>
/// ORML-118 (review change RC2): the SQLite serializer writes a bool column as <c>boolean</c>, so the schema reader
/// must take that spelling as a known storage type of its own rather than fold it into <c>integer</c> or refuse it. The
/// Unit tier reaches the reader's type table through the InternalsVisibleTo grant in Sqlite.csproj.
/// </summary>
public sealed class SqliteBooleanColumnTypeTests
{
    [Theory(DisplayName =
        "a boolean column of the SQLite catalog is the known storage type boolean, in any letter case")]
    [InlineData("boolean")]
    [InlineData("BOOLEAN")]
    [InlineData("Boolean")]
    public void A_boolean_column_is_the_known_boolean_storage_type(string native)
    {
        var fact = Types.Parse(native);

        Assert.Equal(SchemaKnowledge.Known, fact.Knowledge);
        Assert.Null(fact.Reason);
        Assert.Equal(new SchemaStorageType("boolean", null, null), fact.GetKnown());
    }

    [Fact(DisplayName = "the boolean storage type is distinct from the integer one")]
    public void The_boolean_storage_type_is_not_the_integer_storage_type() =>
        Assert.NotEqual(Types.Parse("INTEGER").GetKnown(), Types.Parse("boolean").GetKnown());
}
