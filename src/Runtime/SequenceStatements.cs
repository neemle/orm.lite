using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal interface ISequenceLookup
{
    Node Table();

    Node Holding(string sequence);
}

internal static class SequenceStatements
{
    internal static Task<long> NextAsync(StatementSite site, string sequence, CancellationToken ct) =>
        FirstAsync(NextAsync(site, sequence, 1, ct));

    internal static Task<IReadOnlyList<long>> NextAsync(StatementSite site, string sequence, int count, CancellationToken ct) =>
        DrawAsync(site, Compiled(site.Provider, sequence, count), sequence, count, ct);

    internal static Task<IReadOnlyList<long>> CommittedAsync(
        OrmContext context, string sequence, int count, CancellationToken ct)
    {
        Compiled(context.Provider, sequence, count);
        return InUnitAsync(context, sequence, count, ct);
    }

    internal static async Task<long> FirstAsync(Task<IReadOnlyList<long>> drawn) => (await drawn)[0];

    internal static IReadOnlyList<long> Expanded(long last, long increment, int count)
    {
        var values = new long[count];
        for (var i = 0; i < count; i++) values[i] = last - increment * (count - 1 - i);
        return values;
    }

    private static async Task<IReadOnlyList<long>> InUnitAsync(
        OrmContext context, string sequence, int count, CancellationToken ct)
    {
        await using var unit = await UnitOfWork.BeginAsync(context, ct);
        var values = await unit.NextValuesAsync(sequence, count, ct);
        await unit.CommitAsync(ct);
        return values;
    }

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
        StatementSite site, Statement statement, string sequence, int count, CancellationToken ct)
    {
        try
        {
            var rows = await site.Executor().RowsAsync(statement,
                static row => (Value: row.GetInt64(0), Step: row.FieldCount > 1 ? row.GetInt64(1) : (long?)null), ct);
            if (rows.Count == 0) throw await RefusalAsync(site, sequence, ct);
            return rows[0].Step is { } step
                ? Expanded(rows[0].Value, step, count)
                : rows.ConvertAll(static row => row.Value);
        }
        catch (DbException error) when (error.SqlState == LimitExceededState)
        {
            throw new SequenceExhaustedException(site.Provider.Id, sequence);
        }
        catch (DbException) when (site.Provider.SequenceLookup is not null)
        {
            if (await AnyAsync(site, site.Provider.SequenceLookup.Table(), ct)) throw;
            throw new UnknownSequenceException(site.Provider.Id, sequence);
        }
    }

    private static async Task<InvalidOperationException> RefusalAsync(StatementSite site, string sequence, CancellationToken ct)
    {
        if (site.Provider.SequenceLookup is { } lookup && await AnyAsync(site, lookup.Holding(sequence), ct))
            return new SequenceExhaustedException(site.Provider.Id, sequence);
        return new UnknownSequenceException(site.Provider.Id, sequence);
    }

    private static async Task<bool> AnyAsync(StatementSite site, Node query, CancellationToken ct)
    {
        var statement = StatementCompiler.Compile(query, site.Provider, StatementKind.Read);
        return (await site.Executor().RowsAsync(statement, static row => row.GetString(0), ct)).Count > 0;
    }
}
