using Data = global::Neemle.OrmLite.Postgres.PostgresSchemaDataLiterals;
namespace Neemle.OrmLite.Postgres;

/// <summary>
/// ORML-255 (fresh §803 pass 3 P3-F3): the identity policy of a relation, read from pg_attribute.attidentity and the
/// pg_sequence options (never last_value). An identity the baseline builds keeps its stamp unchanged. Any other policy
/// (GENERATED ALWAYS, another start, increment, bound, cache or CYCLE) is stamped under the identity-policy name with a
/// digest that covers the observed policy, and compare reports it as identity-policy, which needs a manual review.
/// </summary>
internal static class PostgresSchemaIdentity
{
    private const string SequenceKind = "dependent-external:i";

    private const string SequencePrefix = "sequence:";

    private const string PolicyPrefix = "identity-policy:";

    private const string Separator = "|";

    internal static async Task<IReadOnlyList<object?[]>> StampAsync(PostgresSchemaRead read, uint relation,
        IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        if (!rows.Any(Sequence)) return rows;
        var policies = await read.RowsAsync(Data.IdentityPolicy, PostgresSchemaRead.Parameter("relation", relation),
            read.Request.Target.Limits.MaxCatalogObjects, ct);
        var drifted = policies.Where(p => !(bool)p[1]!)
            .ToDictionary(p => SequencePrefix + (string)p[0]!, p => (string)p[2]!, StringComparer.Ordinal);
        return rows.Select(row => Sequence(row) && drifted.TryGetValue((string)row[1]!, out var policy)
            ? new object?[] { row[0], PolicyPrefix + ((string)row[1]!)[SequencePrefix.Length..],
                (string)row[2]! + Separator + policy }
            : row).ToArray();
    }

    private static bool Sequence(object?[] row) => (string)row[0]! == SequenceKind
        && ((string)row[1]!).StartsWith(SequencePrefix, StringComparison.Ordinal);
}
