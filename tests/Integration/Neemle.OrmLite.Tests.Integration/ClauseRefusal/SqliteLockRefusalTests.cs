using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.ClauseRefusal;

public sealed class SqliteLockRefusalTests(SqliteFixture fixture) : LockRefusalSuite<SqliteFixture>(fixture);
