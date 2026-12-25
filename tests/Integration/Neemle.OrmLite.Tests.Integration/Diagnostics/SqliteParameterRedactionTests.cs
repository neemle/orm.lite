using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Diagnostics;

public sealed class SqliteParameterRedactionTests(SqliteFixture fixture)
    : ParameterRedactionSuite<SqliteFixture>(fixture);
