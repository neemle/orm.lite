namespace Neemle.OrmLite.Tests.Integration;

// The admission queue (ORML-142) lets one connection at a time into a SQLite database by default. The shared harnesses
// of the older Integration tests hold a unit of work or a stream and use the same context again, or assert the busy
// error the writer gate raises for a second writer in the same process; both need a second connection, so they open
// their SQLite contexts through here with a larger limit. The Admission tests open their contexts directly and keep the
// default. Another provider keeps its own default.
internal static class IntegrationAdmission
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
