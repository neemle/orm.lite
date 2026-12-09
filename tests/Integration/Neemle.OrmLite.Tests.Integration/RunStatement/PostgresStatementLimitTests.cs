using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// The PostgreSQL half of StatementLimitSuite; "Postgres" in the class name puts it in the CI part that has the server.
public sealed class PostgresStatementLimitTests(ITestOutputHelper output) : StatementLimitSuite("postgres", output);
