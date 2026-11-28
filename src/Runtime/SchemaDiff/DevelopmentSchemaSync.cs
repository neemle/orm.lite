using System.Globalization;

namespace Neemle.OrmLite;

// DEVELOPMENT ONLY: brings the tables of a model into a database by applying the safe additive changes (a missing
// table, a missing nullable column). It is a thin facade over SchemaDiff: Preview observes and compares; Apply refuses
// anything else (a dropped or renamed column, a type, nullability, default or key change, unknown metadata) by throwing
// a DevelopmentSchemaSyncException that lists every change, before any statement runs. It records a
// 9800_development_sync_NNNNNN version in schema_migrations. Do not point it at a database whose data matters: a
// deployed schema changes through reviewed migrations.
public static class DevelopmentSchemaSync
{
    public const string VersionPrefix = "9800_development_sync_";

    internal const string ScopeId = "development";

    private const string CoverageMarker = "__schema_diff_coverage";

    internal static readonly SchemaDiffLimits Limits = new(512, 8192, 8192, 1024, 4096);

    public static async Task<SchemaDiffReport> PreviewAsync(OrmContext context, OrmSchema model,
        CancellationToken ct = default)
    {
        var target = Target(context, model);
        return SchemaDiff.Compare(target, await SchemaDiff.ObserveAsync(context, target, ct));
    }

    // Returns the report it applied; its Status is NoOp when the database already matches the model.
    public static Task<SchemaDiffReport> ApplyAsync(OrmContext context, OrmSchema model,
        CancellationToken ct = default) => ApplyAsync(context, model, SchemaDiffFixtureRunner.RunAsync, ct);

    internal static async Task<SchemaDiffReport> ApplyAsync(OrmContext context, OrmSchema model,
        Func<OrmContext, SchemaDiffFixtureRequest, CancellationToken, Task<SchemaDiffApplyResult>> run,
        CancellationToken ct)
    {
        var target = Target(context, model);
        var report = SchemaDiff.Compare(target, await SchemaDiff.ObserveAsync(context, target, ct));
        if (report.Status == SchemaDiffStatus.NoOp) return report;
        if (report.Status != SchemaDiffStatus.Changes) throw new DevelopmentSchemaSyncException(report);
        var artifact = SchemaDiff.Emit(report, new(NextVersion(report), "OrmLite.Development", "DevelopmentSync"));
        await run(context, new(artifact, SchemaDiffFixtureMode.UpgradeObserved,
            new(artifact.ReviewDigest, ScopeId), new(model, [])), ct);
        return report;
    }

    internal static SchemaDiffTarget Target(OrmContext context, OrmSchema model)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(model);
        var space = (context.Provider as ISchemaDiffProvider)?.DefaultNamespace
            ?? throw new SchemaDiffException(SchemaDiffError.UnsupportedProvider);
        var owned = model.Entities.Where(e => e.Managed).Select(e => e.Table).ToArray();
        return new(model, model.Token, new(ScopeId, space, owned), Limits);
    }

    internal static string NextVersion(SchemaDiffReport report)
    {
        var applied = report.Comparison.Before.History.AppliedVersions.GetKnown();
        var done = applied.Count(v => v.StartsWith(VersionPrefix, StringComparison.Ordinal)
            && !v.Contains(CoverageMarker, StringComparison.Ordinal));
        return VersionPrefix + (done + 1).ToString("D6", CultureInfo.InvariantCulture);
    }
}

public sealed class DevelopmentSchemaSyncException : InvalidOperationException
{
    internal DevelopmentSchemaSyncException(SchemaDiffReport report) : base(Describe(report)) => Report = report;

    public SchemaDiffReport Report { get; }

    private static string Describe(SchemaDiffReport report) =>
        "development schema sync applies only a missing table or a missing nullable column; nothing was applied ("
        + report.Status + "). Changes: ["
        + string.Join("; ", report.Changes.Select(c =>
            c.Kind + " " + c.Object.Table + (c.Object.Column is null ? "" : "." + c.Object.Column)
            + " (" + c.Impact + ", " + c.Category + ")"))
        + "]. Diagnostics: [" + string.Join("; ", report.Diagnostics) + "].";
}
