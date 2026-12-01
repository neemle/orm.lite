namespace Neemle.OrmLite.Postgres;

internal static class PostgresMigrationOptionsDataLiterals
{
    internal const string Statement = "SELECT set_config(@n, @v, true)";

    internal const string NameParameter = "n";

    internal const string ValueParameter = "v";

    internal const string LockSetting = "lock_timeout";

    internal const string StatementSetting = "statement_timeout";

    internal const string MillisecondUnit = "ms";
}
