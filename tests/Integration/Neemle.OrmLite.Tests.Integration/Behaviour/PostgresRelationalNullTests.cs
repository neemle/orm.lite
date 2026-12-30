using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresRelationalNullTests(PostgresFixture fixture)
    : RelationalNullSuite<PostgresFixture>(fixture);
