using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// Runs only with ORMLITE_TEST_POSTGRES set; the CI gate fails when a listed class skipped.
public sealed class PostgresFactAttribute : FactAttribute
{
    public const string Variable = "ORMLITE_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)))
            Skip = "set " + Variable + " to a connection string of a PostgreSQL server that may create databases";
    }
}
