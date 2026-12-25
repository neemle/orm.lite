using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.ClauseRefusal;

public sealed class SqliteReadRefusalTests(SqliteFixture fixture) : ReadRefusalSuite<SqliteFixture>(fixture);
