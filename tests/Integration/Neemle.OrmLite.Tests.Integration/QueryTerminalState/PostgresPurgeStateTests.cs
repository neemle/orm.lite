using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.QueryTerminalState;

public sealed class PostgresPurgeStateTests(PostgresFixture fixture) : PurgeStateSuite<PostgresFixture>(fixture);
