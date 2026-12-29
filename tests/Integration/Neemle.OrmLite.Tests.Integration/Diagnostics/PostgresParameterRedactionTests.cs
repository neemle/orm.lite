using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Diagnostics;

public sealed class PostgresParameterRedactionTests(PostgresFixture fixture)
    : ParameterRedactionSuite<PostgresFixture>(fixture);
