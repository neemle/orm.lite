using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresScalarRefusalTests(PostgresFixture fixture) : ScalarRefusalSuite<PostgresFixture>(fixture);
