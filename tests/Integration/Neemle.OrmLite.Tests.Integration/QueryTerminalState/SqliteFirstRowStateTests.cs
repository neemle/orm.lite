using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.QueryTerminalState;

public sealed class SqliteFirstRowStateTests(SqliteFixture fixture) : FirstRowStateSuite<SqliteFixture>(fixture);
