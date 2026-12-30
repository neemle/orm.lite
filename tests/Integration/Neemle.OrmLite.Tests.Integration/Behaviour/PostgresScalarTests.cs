using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresScalarTests(PostgresFixture fixture) : ScalarSuite<PostgresFixture>(fixture);
