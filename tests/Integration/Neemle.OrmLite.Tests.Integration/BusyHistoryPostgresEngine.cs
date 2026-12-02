namespace Neemle.OrmLite.Tests.Integration;

/// <summary>
/// A PostgreSQL engine whose database carries a long applied migration history, as the engine database of a full run does
/// late in it: each Mapping fixture a test loads registers three migrations, and the registry migration of every new
/// engine database applies all of them (ORML-519). A schema diff recipe lists the applied history of its database and has a
/// size limit, so a test class on this engine fails on EVERY run if it depends on the engine database, not on those runs
/// whose order happens to load many fixtures first. The versions are made up here and nothing registers them in the process.
/// </summary>
public sealed class BusyHistoryPostgresEngine : PostgresEngine
{
    public const int Versions = 200;

    // About a hundred characters each: one recipe line apiece, so two hundred of them alone pass the 490-line limit.
    private static string Version(int i) => "0050_busy_history_" + i.ToString("D3") + "_" + new string('h', 70);

    protected override Task AfterMigrateAsync() => Db.MigrateAsync(Enumerable.Range(0, Versions).Select(i =>
        new MigrationContribution(Version(i), Reversibility.Reversible, _ => ["SELECT 1"], null)));
}
