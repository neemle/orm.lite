using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.ClauseRefusal;

public sealed class SqliteWriteRefusalTests(SqliteFixture fixture) : WriteRefusalSuite<SqliteFixture>(fixture);
