namespace Neemle.OrmLite;

public sealed partial class UnitOfWork
{
    public Task<long> NextValueAsync(string sequence, CancellationToken ct = default) =>
        SequenceStatements.NextAsync(Site(), sequence, ct);

    public Task<IReadOnlyList<long>> NextValuesAsync(string sequence, int count, CancellationToken ct = default) =>
        SequenceStatements.NextAsync(Site(), sequence, count, ct);
}
