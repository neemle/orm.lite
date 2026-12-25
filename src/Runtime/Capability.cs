using System.Globalization;

namespace Neemle.OrmLite;

public enum Capability
{
    PartialIndex,
    AlterConstraint,
    ObjectMarker,
    SessionLock,
    ArrayParameter,
    NullSafeEquality,
    AggregateFilter,
    RowLock,
    KeyPreservingRowLock,
    JsonDocument,
    Upsert,
    Returning,
    IntervalArithmetic,
    NamedLock,
    CatalogGuard,
    ExactDecimal,
    IndexNullsOrdering,
    IndexCollation,
    IndexExpression,
    CommonTableExpression,
    RowLockWait,
    Checkpoint,
    Vacuum,
    Analyze,
    Reindex,
    IntegrityCheck,
    TransactionIsolation,
    MigrationTimeouts,
    MaterializedView,
    Sequence,
    ObjectComment,
    StoredFunction,
    TypedJsonKeyIndex,
    InvertedIndex,
    AlterColumn,
    ExclusiveMaintenance,
    GeneratedUuid,
    OnlineIndex,
    Planted,
}

public enum Support
{
    None,
    Emulated,
    Native,
}

public sealed class CapabilitySet
{
    // The key a manifest line uses for the identifier limit; a provider with no limit prints no such line.
    public const string MaxIdentifierBytesKey = "MaxIdentifierBytes";

    private readonly Dictionary<Capability, Support> _levels;

    private CapabilitySet(Dictionary<Capability, Support> levels, int? maxIdentifierBytes = null)
    {
        _levels = levels;
        MaxIdentifierBytes = maxIdentifierBytes;
    }

    // The most bytes (UTF-8) of an identifier the provider keeps; the server cuts a longer name silently.
    // Null means the provider states no limit.
    public int? MaxIdentifierBytes { get; }

    /// <summary>
    /// The set of a provider: the level of every capability, stated once. There is no default level and no way to start
    /// from "everything", so a capability that is added to <see cref="Capability"/> later is a construction error for a
    /// provider that does not state it, and never a level the provider inherits without a word. Refused with an
    /// <see cref="ArgumentException"/> that names every capability that is missing (in the order of the enum), a
    /// capability stated twice, an undefined <see cref="Capability"/> and an undefined <see cref="Support"/>.
    /// </summary>
    public static CapabilitySet Declare(params (Capability Capability, Support Level)[] levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        var declared = new Dictionary<Capability, Support>();
        foreach (var (capability, level) in levels)
        {
            if (!Enum.IsDefined(capability))
                throw new ArgumentException($"{(int)capability} is not a Capability.", nameof(levels));
            if (!Enum.IsDefined(level))
                throw new ArgumentException(
                    $"{(int)level} is not a Support level (capability {capability}).", nameof(levels));
            if (!declared.TryAdd(capability, level))
                throw new ArgumentException($"The capability {capability} is declared twice.", nameof(levels));
        }
        var missing = Enum.GetValues<Capability>().Where(c => !declared.ContainsKey(c)).ToList();
        if (missing.Count > 0)
            throw new ArgumentException(
                "Every capability must be declared; missing: " + string.Join(", ", missing) + ".", nameof(levels));
        return new CapabilitySet(declared);
    }

    public Support Of(Capability capability) =>
        _levels.TryGetValue(capability, out var level) ? level : Support.None;

    public IReadOnlyList<string> Manifest()
    {
        var lines = Enum.GetValues<Capability>().Select(c => c + "=" + Of(c)).ToList();
        if (MaxIdentifierBytes is { } limit)
            lines.Add(MaxIdentifierBytesKey + "=" + limit.ToString(CultureInfo.InvariantCulture));
        return lines;
    }

    // Replaces the stated level of one capability; an undefined Capability or Support is refused as Declare refuses it.
    public CapabilitySet With(Capability capability, Support level)
    {
        if (!Enum.IsDefined(capability))
            throw new ArgumentException($"{(int)capability} is not a Capability.", nameof(capability));
        if (!Enum.IsDefined(level))
            throw new ArgumentException(
                $"{(int)level} is not a Support level (capability {capability}).", nameof(level));
        var copy = new Dictionary<Capability, Support>(_levels) { [capability] = level };
        return new CapabilitySet(copy, MaxIdentifierBytes);
    }

    public CapabilitySet WithMaxIdentifierBytes(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        return new CapabilitySet(new Dictionary<Capability, Support>(_levels), limit);
    }
}
