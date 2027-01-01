using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresCatalogQueryCostTests
{
    [Fact]
    public async Task Two_keys_to_one_parent_read_its_columns_once()
    {
        static (string, object?)[] Attribute(short number, string name) =>
        [
            ("attnum", number),
            ("attname", name),
            ("type", "uuid"),
            ("attnotnull", true),
        ];

        static (string, object?)[] Key(string name, short number) =>
        [
            ("conname", name),
            ("conkey", new short[] { number }),
            ("confkey", new short[] { 1 }),
            ("relname", "people"),
            ("confdeltype", "a"),
            ("confupdtype", "a"),
        ];

        var database = new FakeDatabase()
            .Answer(FakeDatabase.Rows(
                Attribute(1, "author_id"),
                Attribute(2, "editor_id")))
            .Answer(FakeDatabase.Rows(
                Key("fk_author", 1),
                Key("fk_editor", 2)))
            .Answer(FakeDatabase.Rows(Attribute(1, "person_id")))
            .Answer(FakeDatabase.Rows(Attribute(1, "person_id")));

        var catalog = new PostgresCatalog(
            PostgresProvider.Instance,
            new FakeConnection(database));

        var keys = await catalog.ForeignKeysAsync("docs");

        Assert.Equal(2, keys.Count);
        Assert.All(keys, key =>
            Assert.Equal(["person_id"], key.ReferencedColumns));

        Assert.Equal(3, database.Executed.Count());
    }
}
