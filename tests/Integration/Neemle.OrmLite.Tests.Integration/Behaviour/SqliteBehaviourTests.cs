using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteBehaviourTests(SqliteFixture fixture) : BehaviourSuite<SqliteFixture>(fixture);
