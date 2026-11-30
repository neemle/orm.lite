// §803 FULL proposal (ORML-119/120/121/127, FULL, round 2); placed unchanged except mechanical fixes for QA execution.
using System.IO;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class IdentityRebuildRound2Tests
{
    // QA mechanical wiring (setup hook): register the SQLite provider as the Integration Engine fixture does.
    static IdentityRebuildRound2Tests() => global::Neemle.OrmLite.Sqlite.SqliteProviderFactory.Register();

    private sealed class Doc
    {
        public long Id { get; set; }
        public long Version { get; set; }
        public string Title { get; set; } = "";
    }

    private static EntityDescriptor Descriptor() =>
        EntityDescriptor.Of("Doc", "r2_docs", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Version", "version", ColumnType.Int64, false, false)
            .Property("Title", "title", ColumnType.Text, false, false)
            .GeneratedKey()
            .RowVersion("Version");

    private static object?[] Values(Doc e) =>
        [e.Id, e.Version, e.Title];

    private static Task Insert(OrmContext db, EntityDescriptor d, Doc e) =>
        OrmExec.InsertEntityAsync(
            db, d, e, Values,
            static (row, key) => row.Id = key,
            static (row, version) => row.Version = version);

    [Fact]
    public async Task Rebuild_must_not_allow_a_stale_entity_to_match_a_replacement()
    {
        var folder = Directory.CreateTempSubdirectory("ormlite-r2-rebuild-");
        try
        {
            await using var db = await OrmLite.OpenAsync(new OrmLiteOptions
            {
                Provider = "sqlite",
                Path = Path.Combine(folder.FullName, "test.db"),
                Pooling = false
            });
            var d = Descriptor();
            await db.MigrateAsync(
                OrmSchema.Of("r2_rebuild", d).Contributions());

            var original = new Doc { Title = "original" };
            await Insert(db, d, original);
            var stale = new Doc
            {
                Id = original.Id,
                Version = original.Version,
                Title = "stale overwrite"
            };
            await OrmExec.DeleteEntityAsync(
                db, d, [original.Id], original.Version);

            // An expression default takes the SQLite rebuild path.
            await db.MigrateAsync([
                MigrationContribution.Of(
                    "0100_r2_created",
                    Reversibility.Reversible,
                    [
                        new AddColumn(
                            "r2_docs",
                            new ColumnDef(
                                "created",
                                new TypeRef(ColumnType.Timestamp),
                                true,
                                false,
                                Defaults.Now))
                    ])
            ]);

            var replacement = new Doc { Title = "replacement" };
            await Insert(db, d, replacement);

            await Assert.ThrowsAsync<OptimisticConcurrencyException>(() =>
                OrmExec.UpdateEntityAsync(
                    db, d, stale, Values,
                    static (row, version) => row.Version = version));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
