using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class PostgresStringLikeTests(PostgresFixture fixture) : StringLikeSuite<PostgresFixture>(fixture);
