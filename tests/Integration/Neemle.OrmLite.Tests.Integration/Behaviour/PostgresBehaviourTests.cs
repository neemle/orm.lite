using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresBehaviourTests(PostgresFixture fixture) : BehaviourSuite<PostgresFixture>(fixture);
