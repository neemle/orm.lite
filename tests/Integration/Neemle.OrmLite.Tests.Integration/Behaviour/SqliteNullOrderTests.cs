using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteNullOrderTests(SqliteFixture fixture) : NullOrderSuite<SqliteFixture>(fixture);
