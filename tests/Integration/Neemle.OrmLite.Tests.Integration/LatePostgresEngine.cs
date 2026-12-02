using Neemle.OrmLite.Tests.Integration.Mapping;

namespace Neemle.OrmLite.Tests.Integration;

/// <summary>
/// A PostgreSQL engine whose database is migrated AFTER a number of other Mapping fixtures were loaded: each load registers
/// the fixture's migrations for the rest of the process, and the registry migration of a new database applies every one of
/// them. A test class on this engine runs in the state that the process reaches late in a full run (ORML-519), however
/// few fixtures happened to be loaded before it, so a dependence on that count shows on every run, not on some.
/// </summary>
public sealed class LatePostgresEngine : PostgresEngine
{
    public const int ExtraFixtures = 20;

    protected override Task BeforeMigrateAsync()
    {
        for (var i = 0; i < ExtraFixtures; i++)
            MappingGenerator.Run("[Table(\"late_registry_" + i + "\")] public class LateRegistry" + i
                + " { [Key] public Guid Id { get; set; } public string Name { get; set; } = \"\"; }").Load();
        return Task.CompletedTask;
    }
}
