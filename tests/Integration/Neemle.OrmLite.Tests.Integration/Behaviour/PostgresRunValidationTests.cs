using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresRunValidationTests(PostgresFixture fixture)
    : RunValidationSuite<PostgresFixture>(fixture);
