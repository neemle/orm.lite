using Neemle.OrmLite.Tests.Behaviour;
using Neemle.OrmLite.Tests.QueryTerminalState;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.QueryTerminalState;

public sealed class SqliteTerminalCensusTests(SqliteFixture fixture) : IClassFixture<SqliteFixture>
{
    [Theory(DisplayName = "AC7: no terminal writes the query it is called on: after it the select, filters, bound " +
        "parameters, aggregates, projection and update render as before (SQLite, executed)")]
    [MemberData(nameof(TerminalCensus.SqliteRows), MemberType = typeof(TerminalCensus))]
    public async Task Sqlite_terminals_leave_the_query_as_they_found_it(string name, bool paged) =>
        await TerminalCensus.AssertUnchangedAsync(fixture.Context, name, paged);
}
