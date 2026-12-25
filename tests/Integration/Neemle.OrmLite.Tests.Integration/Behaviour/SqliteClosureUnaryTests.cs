using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteClosureUnaryTests(SqliteFixture fixture) : ClosureUnarySuite<SqliteFixture>(fixture);
