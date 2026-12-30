using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresDataLiteralTests(PostgresFixture fixture) : DataLiteralSuite<PostgresFixture>(fixture);
