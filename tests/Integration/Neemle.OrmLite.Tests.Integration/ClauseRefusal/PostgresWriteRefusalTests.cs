using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.ClauseRefusal;

public sealed class PostgresWriteRefusalTests(PostgresFixture fixture) : WriteRefusalSuite<PostgresFixture>(fixture);
