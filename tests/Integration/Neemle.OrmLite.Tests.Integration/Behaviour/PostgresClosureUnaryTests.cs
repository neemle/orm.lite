using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresClosureUnaryTests(PostgresFixture fixture) : ClosureUnarySuite<PostgresFixture>(fixture);
