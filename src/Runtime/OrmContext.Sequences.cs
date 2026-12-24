namespace Neemle.OrmLite;

public sealed partial class OrmContext
{
    public Task<long> NextValueAsync(string sequence, CancellationToken ct = default)
    {
        RequirePrimary(nameof(NextValueAsync));
        return SequenceStatements.FirstAsync(DrawnAsync(sequence, 1, ct));
    }

    public Task<IReadOnlyList<long>> NextValuesAsync(string sequence, int count, CancellationToken ct = default)
    {
        RequirePrimary(nameof(NextValuesAsync));
        return DrawnAsync(sequence, count, ct);
    }

    private Task<IReadOnlyList<long>> DrawnAsync(string sequence, int count, CancellationToken ct) =>
        Provider.SequenceLookup is null
            ? SequenceStatements.NextAsync(Site(), sequence, count, ct)
            : SequenceStatements.CommittedAsync(this, sequence, count, ct);
}
