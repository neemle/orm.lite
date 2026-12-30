using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteStringLikeTests(SqliteFixture fixture) : StringLikeSuite<SqliteFixture>(fixture);
