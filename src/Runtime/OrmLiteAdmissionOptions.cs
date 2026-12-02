namespace Neemle.OrmLite;

/// <summary>
/// The admission queue's limits (<c>OrmLite:Admission</c>): how many connections of one pool a context holds at a time
/// before the next caller waits in arrival order. Only the Request and Background lanes are limited; the Ops lane never
/// waits. A limit that is not set keeps the provider's default for that pool (docs/configuration.md). There is no queue
/// length, queue timeout or switch: the queue never rejects, and the caller's cancellation is the only way out of it.
/// </summary>
public sealed class OrmLiteAdmissionOptions
{
    internal const string Prefix = "Admission:";

    internal static readonly string[] SettingNames =
    [
        nameof(Request) + ":" + nameof(OrmLiteLaneAdmissionOptions.MaxActive),
        nameof(Background) + ":" + nameof(OrmLiteLaneAdmissionOptions.MaxActive),
    ];

    /// <summary>The limit of the Request lane (the lane of ordinary requests).</summary>
    public OrmLiteLaneAdmissionOptions Request { get; } = new();

    /// <summary>The limit of the Background lane.</summary>
    public OrmLiteLaneAdmissionOptions Background { get; } = new();

    internal void Apply(string name, string value, string source)
    {
        var lane = SettingNames.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
        if (lane is null)
            throw new ArgumentException(
                $"'{source}' is not an Orm.Lite setting; the Admission settings are {string.Join(", ", SettingNames)}.");
        var parsed = OrmLiteOptions.Integer(value, source);
        if (lane.StartsWith(nameof(Request), StringComparison.Ordinal)) Request.MaxActive = parsed;
        else Background.MaxActive = parsed;
    }

    internal void Overlay(OrmLiteAdmissionOptions other)
    {
        Request.MaxActive = other.Request.MaxActive ?? Request.MaxActive;
        Background.MaxActive = other.Background.MaxActive ?? Background.MaxActive;
    }

    // Refuses a limit below 1 by its full key, before the provider or any pool exists.
    internal void Validate()
    {
        Check(Request.MaxActive, OrmLiteOptions.DefaultSection + ":" + Prefix + SettingNames[0]);
        Check(Background.MaxActive, OrmLiteOptions.DefaultSection + ":" + Prefix + SettingNames[1]);
    }

    private static void Check(int? value, string key)
    {
        if (value is < 1)
            throw new ArgumentOutOfRangeException(key, value,
                $"{key} is {value}; a limit is at least 1 (leave it unset for the provider's default).");
    }
}

/// <summary>One lane's admission limit.</summary>
public sealed class OrmLiteLaneAdmissionOptions
{
    /// <summary>
    /// The most connections of this lane's pool held at once; further callers wait in arrival order, never rejected.
    /// Null keeps the provider's default for the pool. Must be at least 1 when set.
    /// </summary>
    public int? MaxActive { get; set; }
}
