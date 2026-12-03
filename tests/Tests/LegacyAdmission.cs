namespace Neemle.OrmLite.Tests;

// The admission queue (ORML-142) lets one connection at a time into a SQLite database by default. Many tests of this
// project hold a unit of work or a stream and use the same context again, or assert the busy error the writer gate
// raises for a second writer in the same process; both need a second connection, so the harnesses that open SQLite
// contexts for them state a larger limit here, in one place. Another provider keeps its own default, and the queue
// itself is proved by the Unit and Integration tiers, which keep the SQLite default.
internal static class LegacyAdmission
{
    internal const int Limit = 64;

    internal static OrmLiteOptions Widen(OrmLiteOptions options)
    {
        if (!string.Equals(options.Provider?.Trim(), "sqlite", StringComparison.OrdinalIgnoreCase)) return options;
        options.Admission.Request.MaxActive ??= Limit;
        options.Admission.Background.MaxActive ??= Limit;
        return options;
    }

    internal static Task<OrmContext> OpenAsync(OrmLiteOptions options, CancellationToken ct = default) =>
        OrmLite.OpenAsync(Widen(options), ct);
}
