using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal static class SequenceStatements
{
    internal static Task<long> NextAsync(StatementSite site, string sequence, CancellationToken ct) =>
        FirstAsync(NextAsync(site, sequence, 1, ct));

    internal static Task<IReadOnlyList<long>> NextAsync(StatementSite site, string sequence, int count, CancellationToken ct) =>
        DrawAsync(site, Compiled(site.Provider, sequence, count), sequence, ct);

    private static Statement Compiled(ISqlProvider provider, string sequence, int count)
    {
        ArgumentException.ThrowIfNullOrEmpty(sequence);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        NameRules.Name(provider, "sequence", nameof(sequence), sequence);
        return Statement.Compiled(new NextValue(sequence, count), provider, StatementKind.Write, null,
            new StatementShape.Shape(StatementKind.Write, null, false));
    }

    private const string LimitExceededState = "2200H";

    private static async Task<IReadOnlyList<long>> DrawAsync(
        StatementSite site, Statement statement, string sequence, CancellationToken ct)
    {
        try
        {
            var values = await site.Executor().RowsAsync(statement, static row => row.GetInt64(0), ct);
            return values.Count > 0 ? values : throw new UnknownSequenceException(site.Provider.Id, sequence);
        }
        catch (DbException error) when (error.SqlState == LimitExceededState)
        {
            throw new SequenceExhaustedException(site.Provider.Id, sequence);
        }
    }

    private static async Task<long> FirstAsync(Task<IReadOnlyList<long>> drawn) => (await drawn)[0];
}
