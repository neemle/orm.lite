using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresBackslashLiteralTests(PostgresFixture fixture)
    : BackslashLiteralSuite<PostgresFixture>(fixture);
