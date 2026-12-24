namespace Neemle.OrmLite;

public sealed partial class OrmContext
{
    public Task<long> NextValueAsync(string sequence, CancellationToken ct = default)
    {
        RequirePrimary(nameof(NextValueAsync));
        return SequenceStatements.NextAsync(Site(), sequence, ct);
    }

    public Task<IReadOnlyList<long>> NextValuesAsync(string sequence, int count, CancellationToken ct = default)
    {
        RequirePrimary(nameof(NextValuesAsync));
        return SequenceStatements.NextAsync(Site(), sequence, count, ct);
    }
}
