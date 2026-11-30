using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The write shape of an entity: an ordered composite key (ORML-119), a database-generated key (ORML-120) and a row
/// version (ORML-121). Each is supported only in its plain form; any other declaration is an error here and the
/// generated code is emitted as if the declaration were absent.
/// </summary>
internal static class WriteModel
{
    internal const int MaxKeyParts = 4;

    private static readonly DiagnosticDescriptor InvalidCompositeKey = new DiagnosticDescriptor(
        id: "ORMLITE040",
        title: "A composite key must be 2 to 4 ordered, non-nullable Guid, string, int or long parts",
        messageFormat: "'{0}' declares a composite key that is not supported: {1}. No keyed get, update or delete is "
            + "generated for '{0}'.",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor InvalidGeneratedKey = new DiagnosticDescriptor(
        id: "ORMLITE041",
        title: "[DatabaseGenerated] must be on the sole non-nullable int or long key",
        messageFormat: "[DatabaseGenerated] on '{0}' is not supported: {1}. The key is written as an ordinary key.",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor InvalidVersion = new DiagnosticDescriptor(
        id: "ORMLITE042",
        title: "[Version] must be on one non-nullable long property that is not a key",
        messageFormat: "[Version] on '{0}' is not supported: {1}. The property is written as an ordinary column.",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly string[] PartTypes = ["Uuid", "Text", "Int32", "Int64"];

    private static List<Prop> Keys(Entity e) => e.Props.Where(p => p.IsKey).ToList();

    /// <summary>Several keys of a table with an Order on at least one: a composite key was meant.</summary>
    internal static bool Declared(Entity e) => !e.IsView && Keys(e) is { Count: > 1 } keys && keys.Any(k => k.KeyOrder != 0);

    /// <summary>The keys form one supported composite key and none was lost.</summary>
    internal static bool Composite(Entity e) => Declared(e) && CompositeIssue(e) is null && e.LostKeys.IsDefaultOrEmpty;

    /// <summary>The key parts in key order.</summary>
    internal static IReadOnlyList<Prop> Parts(Entity e) => Keys(e).OrderBy(k => k.KeyOrder).ToList();

    private static string? CompositeIssue(Entity e)
    {
        var keys = Keys(e);
        if (keys.Count > MaxKeyParts) return "it has " + keys.Count + " key parts and a composite key has 2 to " + MaxKeyParts;
        if (keys.FirstOrDefault(k => k.KeyOrder == 0) is { } unordered)
            return "'" + unordered.Name + "' has no [Key(Order = n)]; number every part from 1";
        if (!keys.Select(k => k.KeyOrder).OrderBy(o => o).SequenceEqual(Enumerable.Range(1, keys.Count)))
            return "the orders are " + string.Join(", ", keys.Select(k => k.KeyOrder)) + " and must be 1 to " + keys.Count
                + ", each once";
        if (keys.FirstOrDefault(k => k.Nullable) is { } nullable)
            return "the part '" + nullable.Name + "' is nullable";
        // The storage type alone would let an enum through (it is stored as text); the part must be read as one of the four.
        return keys.FirstOrDefault(k => !PartTypes.Contains(k.Type) || k.Read == "Enum") is { } other
            ? "the part '" + other.Name + "' is not a Guid, string, int or long"
            : null;
    }

    /// <summary>The key the database produces, or null when there is none or the declaration is refused.</summary>
    internal static Prop? GeneratedKey(Entity e) => GeneratedIssue(e) is null ? e.Props.FirstOrDefault(p => p.Generated) : null;

    private static string? GeneratedIssue(Entity e)
    {
        if (Unmapped(e, e.GeneratedMarks) is { } excluded) return excluded;
        var marked = e.Props.Where(p => p.Generated).ToList();
        if (marked.Count == 0) return "";
        var key = marked[0];
        if (e.IsView) return "a view is not written";
        if (marked.Count > 1 || !key.IsKey || Keys(e).Count > 1 || !e.LostKeys.IsDefaultOrEmpty)
            return "it must mark the one and only key";
        if (key.Nullable || key.Type is not ("Int32" or "Int64")) return "the key '" + key.Name + "' is not a non-nullable int or long";
        if (key.InitOnly) return "the key '" + key.Name + "' is init-only, so the produced key cannot be set on the entity";
        return e.Props.Length == 1 ? "the entity has no column besides the key, so an insert would write nothing" : null;
    }

    /// <summary>The row version, or null when there is none or the declaration is refused.</summary>
    internal static Prop? Version(Entity e) => VersionIssue(e) is null ? e.Props.FirstOrDefault(p => p.Version) : null;

    private static string? VersionIssue(Entity e)
    {
        if (Unmapped(e, e.VersionMarks) is { } excluded) return excluded;
        var marked = e.Props.Where(p => p.Version).ToList();
        if (marked.Count == 0) return "";
        if (e.IsView) return "a view is not written";
        if (marked.Count > 1) return "it marks " + marked.Count + " properties and an entity has one version";
        var version = marked[0];
        if (version.IsKey) return "'" + version.Name + "' is a key";
        if (version.InitOnly) return "'" + version.Name + "' is init-only, so the next version cannot be set on the entity";
        return version.Nullable || version.Type != "Int64"
            ? "'" + version.Name + "' is not a non-nullable long"
            : null;
    }

    // ORML-120/121: a mark on a property that is not a column (excluded with [NotAColumn], not mappable, or an indexer,
    // fresh §803 pass 2 R2-F1) would vanish.
    private static string? Unmapped(Entity e, EquatableArray<string> marks) =>
        marks.FirstOrDefault(m => e.Props.All(p => p.Name != m)) is { } name
            ? "'" + name + (name == WellKnownMemberNames.Indexer
                ? "' is an indexer, not a mapped column"
                : "' is not a mapped column (it is excluded, for example with [NotAColumn])") + ", so it is never written"
            : null;

    /// <summary>
    /// ORML-119: the only key is part 1 at most; a higher Order means a part of a composite key is missing. Such an entity
    /// is ORMLITE040 and gets no keyed get, update or delete (fresh §803 pass 2 R2-F3).
    /// </summary>
    internal static bool LoneOrder(Entity e) => !e.IsView && Keys(e) is [{ KeyOrder: > 1 }];

    private static string? LoneOrderIssue(Entity e) => LoneOrder(e) ? LoneOrderReason(Keys(e)[0]) : null;

    private static string LoneOrderReason(Prop lone) =>
        "'" + lone.Name + "' is the only key and has [Key(Order = " + lone.KeyOrder + ")], so the other parts are "
            + "missing; number every part from 1, or leave the Order out of a single key";

    /// <summary>The descriptor calls of the write shape, after the columns.</summary>
    internal static CsExpression Describe(CsExpression d, Entity e)
    {
        if (Composite(e)) d = d.Dot("CompositeKey").Of(Syn.Strs(Parts(e).Select(p => p.Name)));
        if (GeneratedKey(e) is not null) d = d.Dot("GeneratedKey").Of();
        return Version(e) is { } version ? d.Dot("RowVersion").Of(Syn.Str(version.Name)) : d;
    }

    internal static void Report(SourceProductionContext spc, Entity e)
    {
        var at = e.Location;
        if ((Declared(e) ? CompositeIssue(e) : LoneOrderIssue(e)) is { } composite)
            spc.ReportDiagnostic(Diagnostic.Create(InvalidCompositeKey, at, e.Type, composite));
        if (GeneratedIssue(e) is { Length: > 0 } generated)
            spc.ReportDiagnostic(Diagnostic.Create(InvalidGeneratedKey, at, e.Type, generated));
        if (VersionIssue(e) is { Length: > 0 } version)
            spc.ReportDiagnostic(Diagnostic.Create(InvalidVersion, at, e.Type, version));
    }
}
