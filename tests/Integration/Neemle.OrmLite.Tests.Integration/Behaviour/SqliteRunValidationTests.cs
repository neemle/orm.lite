using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

public sealed class SqliteRunValidationTests(SqliteFixture fixture)
    : RunValidationSuite<SqliteFixture>(fixture);
