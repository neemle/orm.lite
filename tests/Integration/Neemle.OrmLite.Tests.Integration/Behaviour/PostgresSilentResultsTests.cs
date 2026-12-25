using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresSilentResultsTests(PostgresFixture fixture) : SilentResultsSuite<PostgresFixture>(fixture);
