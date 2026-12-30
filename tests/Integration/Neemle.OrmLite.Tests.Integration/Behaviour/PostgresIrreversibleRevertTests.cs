using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresIrreversibleRevertTests(PostgresFixture fixture)
    : IrreversibleRevertSuite<PostgresFixture>(fixture);
