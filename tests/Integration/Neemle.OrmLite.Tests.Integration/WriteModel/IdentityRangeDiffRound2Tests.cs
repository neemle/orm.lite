// §803 FULL proposal (ORML-119/120/121/127, FULL, round 2); placed unchanged except mechanical fixes for QA execution.
using System.IO;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class IdentityRangeDiffRound2Tests
{
    // QA mechanical wiring (setup hook): register the SQLite provider as the Integration Engine fixture does.
    static IdentityRangeDiffRound2Tests() => global::Neemle.OrmLite.Sqlite.SqliteProviderFactory.Register();

    private static EntityDescriptor Entity(ColumnType keyType) =>
        EntityDescriptor.Of("Item", "r2_items", true)
            .Property("Id", "id", keyType, false, true)
            .Property("Note", "note", ColumnType.Text, true, false)
            .GeneratedKey();

    [Fact]
    public async Task Int_identity_requires_its_physical_range_constraint()
    {
        var folder = Directory.CreateTempSubdirectory("ormlite-r2-range-");
        try
        {
            await using var db = await OrmLite.OpenAsync(new OrmLiteOptions
            {
                Provider = "sqlite",
                Path = Path.Combine(folder.FullName, "test.db"),
                Pooling = false
            });

            // This baseline deliberately has AUTOINCREMENT but no int CHECK.
            await db.MigrateAsync(
                OrmSchema.Of("r2_range", Entity(ColumnType.Int64))
                    .Contributions());

            var target = new SchemaDiffTarget(
                OrmSchema.Of("r2_range", Entity(ColumnType.Int32)),
                "v2",
                new("r2-range", "main", ["r2_items"]),
                new(8, 40, 400, 20, 500));

            var report = Diff.Compare(
                target, await Diff.ObserveAsync(db, target));

            Assert.Equal(SchemaDiffStatus.ManualRequired, report.Status);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
