using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteSilentResultsTests(SqliteFixture fixture) : SilentResultsSuite<SqliteFixture>(fixture);
