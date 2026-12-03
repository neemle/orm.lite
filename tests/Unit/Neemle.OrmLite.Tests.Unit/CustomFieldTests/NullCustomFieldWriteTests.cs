using System;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>§803 reviewer test (ORML-310, FULL, round 1): an explicit null bag binds the empty object through InsertMany, upsert and Set (F310-1).</summary>
public sealed class NullCustomFieldWriteTests
{
    private sealed class Doc
    {
        public Guid Id { get; set; }
        public CustomFields Fields { get; set; } = new();
    }

    static NullCustomFieldWriteTests() =>
        OrmMeta.Register<Doc>(
            EntityDescriptor.Of("Doc", "unit_null_custom_fields", true)
                .Property("Id", "id", ColumnType.Uuid, false, true)
                .Property("Fields", "fields", ColumnType.Json, false, false)
                .JsonColumn("Fields", CustomFields.Writer));

    [Theory]
    [InlineData("postgres", "insertMany")]
    [InlineData("sqlite", "insertMany")]
    [InlineData("postgres", "upsert")]
    [InlineData("sqlite", "upsert")]
    [InlineData("postgres", "set")]
    [InlineData("sqlite", "set")]
    public void An_explicit_null_bag_binds_the_empty_object(
        string provider, string operation)
    {
        var store = new FakeDatabase();
        ISqlProvider sqlProvider = provider == "postgres"
            ? PostgresProvider.Instance
            : SqliteProvider.Instance;

        var query = new Query<Doc>(
            new OrmContext(store.Source(), sqlProvider),
            _ => new Doc());

        var row = new Row<Doc>()
            .With(d => d.Id, Guid.Empty)
            .With(d => d.Fields, null);

        Statement statement = operation switch
        {
            "insertMany" => query.CompileInsertMany([row]),
            "upsert" => query.CompileUpsert(
                row, [d => d.Id], OnConflict.DoNothing),
            "set" => query.Where(d => d.Id == Guid.Empty)
                .Set(d => d.Fields, null)
                .CompileUpdate(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        var document = Assert.Single(
            statement.Parameters, p => p.Value is Jsonb);

        Assert.Equal("{}", ((Jsonb)document.Value!).Json);
        Assert.Empty(store.Executed);
    }
}
