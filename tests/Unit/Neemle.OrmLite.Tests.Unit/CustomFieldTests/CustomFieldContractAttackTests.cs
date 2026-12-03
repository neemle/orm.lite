using System;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>§803 reviewer test (ORML-310, FULL, round 1): a null bag in a Row is written as the empty object through InsertMany and upsert (F310-1).</summary>
public sealed class CustomFieldContractAttackTests
{
    private sealed class Doc
    {
        public Guid Id { get; set; }
        public CustomFields Fields { get; set; } = new();
    }

    static CustomFieldContractAttackTests() =>
        OrmMeta.Register<Doc>(
            EntityDescriptor.Of("Doc", "unit_custom_null_bags", true)
                .Property("Id", "id", ColumnType.Uuid, false, true)
                .Property("Fields", "fields", ColumnType.Json, false, false)
                .JsonColumn("Fields", CustomFields.Writer));

    // T1: all four cases fail Assert.Contains: the field parameter is
    // null, and no Jsonb containing "{}" exists in the statement.
    [Theory]
    [InlineData("postgres", false)]
    [InlineData("postgres", true)]
    [InlineData("sqlite", false)]
    [InlineData("sqlite", true)]
    public void Null_bag_in_a_row_is_bound_as_an_empty_object(
        string provider, bool upsert)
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

        var statement = upsert
            ? query.CompileUpsert(row, [d => d.Id], OnConflict.DoNothing)
            : query.CompileInsertMany([row]);

        Assert.Contains(
            statement.Parameters,
            p => p.Value is Jsonb json && json.Json == "{}");
    }
}
