using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresEnumOrderTests(PostgresFixture fixture) : EnumOrderSuite<PostgresFixture>(fixture);
