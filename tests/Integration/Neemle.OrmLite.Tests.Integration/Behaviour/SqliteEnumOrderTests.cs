using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteEnumOrderTests(SqliteFixture fixture) : EnumOrderSuite<SqliteFixture>(fixture);
