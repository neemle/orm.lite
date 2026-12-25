using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteScalarTests(SqliteFixture fixture) : ScalarSuite<SqliteFixture>(fixture);
