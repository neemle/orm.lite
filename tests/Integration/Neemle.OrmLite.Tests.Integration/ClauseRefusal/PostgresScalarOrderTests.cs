using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.ClauseRefusal;

public sealed class PostgresScalarOrderTests(PostgresFixture fixture) : ScalarOrderSuite<PostgresFixture>(fixture);
