using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteIrreversibleRevertTests(SqliteFixture fixture)
    : IrreversibleRevertSuite<SqliteFixture>(fixture);
