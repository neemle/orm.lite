using System.Globalization;

namespace Neemle.OrmLite;

// DEVELOPMENT ONLY: brings the tables of a model into a database by applying the safe additive changes (a missing
// table, a missing nullable column). It is a thin facade over SchemaDiff: Preview observes and compares; Apply refuses
// anything else (a dropped or renamed column, a type, nullability, default or key change, unknown metadata) by throwing
// a DevelopmentSchemaSyncException that lists every change, before any statement runs. A model whose baseline is not
// in the history yet is created by its own migrations; otherwise the additions are recorded as one
// 9800_development_sync_NNNNNN version in schema_migrations. Do not point it at a database whose data matters: a
// deployed schema changes through reviewed migrations.
public static class DevelopmentSchemaSync
{
    public const string VersionPrefix = "9800_development_sync_";

    internal const string ScopeId = "development";

    private const int SequenceDigits = 6;

    internal static readonly SchemaDiffLimits Limits = new(512, 8192, 8192, 1024, 4096);

    public static async Task<SchemaDiffReport> PreviewAsync(OrmContext context, OrmSchema model,
        CancellationToken ct = default)
    {
        var target = Target(context, model);
        return SchemaDiff.Compare(target, await SchemaDiff.ObserveAsync(context, target, ct));
    }

    // Returns the report it applied; its Status is NoOp when the database already matches the model.
    public static async Task<SchemaDiffReport> ApplyAsync(OrmContext context, OrmSchema model,
        CancellationToken ct = default)
    {
        var target = Target(context, model);
        // A ForReads() context is refused before the replica is observed; Preview stays allowed there.
        context.RequirePrimary(nameof(ApplyAsync));
        var report = SchemaDiff.Compare(target, await SchemaDiff.ObserveAsync(context, target, ct));
        if (report.Status == SchemaDiffStatus.NoOp) return report;
        if (report.Status != SchemaDiffStatus.Changes) throw new DevelopmentSchemaSyncException(report);
        if (!report.Comparison.Before.History.AppliedVersions.GetKnown()
                .Contains(OrmSchema.BaselinePrefix + model.Token, StringComparer.Ordinal))
        {
            // Without the model's baseline the comparison admits no existing model table, so every change is a
            // CreateTable of a plain table, and the model's own migrations create exactly those tables.
            await MigrationRunner.RunAsync(context.DataSource, context.Provider, model.Contributions(), ct);
            return report;
        }
        var artifact = SchemaDiff.Emit(report, new(NextVersion(report), "OrmLite.Development", "DevelopmentSync"));
        await SchemaDiffFixtureRunner.RunAsync(context, new(artifact, SchemaDiffFixtureMode.UpgradeObserved,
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

    // The next number after the highest development sync in the history (its version or its coverage row).
    internal static string NextVersion(SchemaDiffReport report)
    {
        var last = report.Comparison.Before.History.AppliedVersions.GetKnown()
            .Where(v => v.StartsWith(VersionPrefix, StringComparison.Ordinal))
            .Select(Sequence)
            .DefaultIfEmpty(0).Max();
        return VersionPrefix + (last + 1).ToString("D" + SequenceDigits, CultureInfo.InvariantCulture);
    }

    // The six-digit number after the prefix: the row ends there or goes on with "_" (the identity of the sync and its
    // coverage suffix). Any other row under the prefix (a seventh digit, a trailing newline) is history this facade
    // cannot extend.
    private static int Sequence(string version)
    {
        var digits = version.AsSpan(Math.Min(VersionPrefix.Length, version.Length));
        return digits.Length >= SequenceDigits && int.TryParse(digits[..SequenceDigits], NumberStyles.None,
                CultureInfo.InvariantCulture, out var n)
            && (digits.Length == SequenceDigits || digits[SequenceDigits] == '_')
            ? n : throw new SchemaDiffException(SchemaDiffError.HistoryMismatch);
    }
}
