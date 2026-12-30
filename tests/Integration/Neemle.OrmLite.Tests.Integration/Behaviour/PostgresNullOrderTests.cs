using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresNullOrderTests(PostgresFixture fixture) : NullOrderSuite<PostgresFixture>(fixture);
