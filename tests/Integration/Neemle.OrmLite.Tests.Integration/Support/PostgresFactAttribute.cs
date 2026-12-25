using Xunit;

namespace Neemle.OrmLite.Tests.Nodes;

public sealed class PostgresFactAttribute : FactAttribute
{
    public const string Variable = "ORMLITE_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)))
            Skip = "set " + Variable + " to a connection string of a PostgreSQL server that may create databases";
    }
}
