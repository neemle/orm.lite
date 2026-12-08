namespace Neemle.OrmLite.Tests.Integration;

/// <summary>
/// A PostgreSQL engine whose database carries 200 applied migration versions, as the engine database of a full run
/// does late in it: each Mapping fixture a test loads registers three migrations, and the registry migration of
/// every new engine database applies all of them (ORML-519). A schema diff recipe lists the applied history of its
/// database and has a size limit. A test class on this engine passes only if its recipe does not come from the
/// engine database: the body that used it (before the per-test database) fails the pin on every run with
/// SchemaDiffException LimitExceeded, raised at SchemaSourceBuilder.Finish, and only because these versions sort
/// BELOW the recipe prefix 0099_ of the tests (an applied version at or after it is refused earlier, as
/// HistoryMismatch, by SchemaRecipeValidation). The pin proves nothing about the product limit beyond that. The
/// versions are made up here and nothing registers them in the process.
/// </summary>
public sealed class BusyHistoryPostgresEngine : PostgresEngine
{
    public const int Versions = 200;

    // About a hundred characters each: one recipe line apiece, so two hundred of them alone pass the 490-line limit.
    // The prefix sorts below every recipe prefix of the tests (0099_), above the baseline (0000_baseline_): keep it so.
    private static string Version(int i) => "0050_busy_history_" + i.ToString("D3") + "_" + new string('h', 70);

    protected override Task AfterMigrateAsync() => Db.MigrateAsync(Enumerable.Range(0, Versions).Select(i =>
        new MigrationContribution(Version(i), Reversibility.Reversible, _ => ["SELECT 1"], null)));
}
