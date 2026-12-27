using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.ClauseRefusal;

public sealed class SqliteScalarOrderTests(SqliteFixture fixture) : ScalarOrderSuite<SqliteFixture>(fixture);
