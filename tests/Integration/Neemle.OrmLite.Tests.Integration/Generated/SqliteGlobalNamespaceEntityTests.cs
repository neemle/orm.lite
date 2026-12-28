using Neemle.OrmLite.Sqlite;
using Xunit;
using static Neemle.OrmLite.Tests.GlobalNamespaceSources;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests.Integration.Generated;

[Collection(ProcessStateCollection.Name)]
[ForgetsFixtureMigrations]
public sealed class SqliteGlobalNamespaceEntityTests
{
    [Fact(DisplayName = "the generated repository of a global-namespace entity writes and reads a row on SQLite")]
    public async Task A_global_namespace_entity_round_trips()
    {
        var (_, _, output) = RunWhole(Usings + GlobalEntities);
        var model = GeneratedModel.Of(output);
        var folder = Directory.CreateTempSubdirectory("ormlite-global-").FullName;
        try
        {
            SqliteProviderFactory.Register();
            await using var db = await LegacyAdmission.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = Path.Combine(folder, "g.db") });
            await db.MigrateAsync(model.Contributions);
            var orm = model.Class("GardenOrm");
            var garden = Activator.CreateInstance(orm.Assembly.GetType("Garden", throwOnError: true)!)!;
            dynamic g = garden;
            var id = Guid.NewGuid();
            g.Id = id;
            g.Name = "front";
            var insert = orm.GetMethods().Single(m => m.Name == "InsertAsync" && m.GetParameters().Length == 2);
            await (Task)insert.Invoke(null, [db, garden])!;
            var get = orm.GetMethods().Single(m => m.Name == "GetAsync" && m.GetParameters().Length == 2);
            var task = (Task)get.Invoke(null, [db, id])!;
            await task;
            dynamic? found = task.GetType().GetProperty("Result")!.GetValue(task);
            Assert.Equal("front", (string)found!.Name);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, true);
        }
    }
}
