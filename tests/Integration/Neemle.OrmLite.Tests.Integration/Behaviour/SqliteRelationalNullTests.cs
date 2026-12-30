using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteRelationalNullTests(SqliteFixture fixture) : RelationalNullSuite<SqliteFixture>(fixture);
