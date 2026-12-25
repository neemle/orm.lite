using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.ClauseRefusal;

public sealed class PostgresLockRefusalTests(PostgresFixture fixture) : LockRefusalSuite<PostgresFixture>(fixture);
