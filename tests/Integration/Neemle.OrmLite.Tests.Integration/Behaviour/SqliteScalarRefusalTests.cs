using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteScalarRefusalTests(SqliteFixture fixture) : ScalarRefusalSuite<SqliteFixture>(fixture);
