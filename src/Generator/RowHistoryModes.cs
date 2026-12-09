using System;
using System.Collections.Immutable;
using System.Linq;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using SoftDeclaration = Neemle.OrmLite.Generator.OrmGenerator.SoftDeclaration;

namespace Neemle.OrmLite.Generator;

internal enum HistoryMode
{
    Off = 0,
    Orm = 1,
    Trigger = 2,
}

internal readonly record struct HistoryOption(HistoryMode? Mode, string? Rejected);

internal static class RowHistoryModes
{
    internal const string Property = "build_property.OrmLiteRowHistory";

    internal const string OptionStep = "OrmLiteHistoryOption";

    internal const string ResolvedStep = "OrmLiteResolvedEntities";

    private const int ShownLength = 64;

    internal static HistoryOption Read(string? raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0) return default;
        foreach (var mode in new[] { HistoryMode.Off, HistoryMode.Orm, HistoryMode.Trigger })
            if (string.Equals(text, mode.ToString(), StringComparison.OrdinalIgnoreCase))
                return new HistoryOption(mode, null);
        return new HistoryOption(null, Shown(raw!));
    }

    internal static ImmutableArray<Entity> Resolve(ImmutableArray<Entity> entities, HistoryOption option) =>
        entities.Select(e => e.Soft is not { } soft ? e : e with { Soft = Resolved(soft, option) }).ToImmutableArray();

    private static SoftDeclaration Resolved(SoftDeclaration soft, HistoryOption option)
    {
        if (soft.DeclaredHistory is { } declared)
            return Enum.IsDefined(typeof(HistoryMode), declared)
                ? soft with { Mode = (HistoryMode)declared, ModeExplicit = true, UndefinedHistory = null }
                : soft with { Mode = HistoryMode.Trigger, ModeExplicit = true, UndefinedHistory = declared };
        return option.Mode is { } mode
            ? soft with { Mode = mode, ModeExplicit = true }
            : soft with { Mode = HistoryMode.Trigger, ModeExplicit = false };
    }

    private static string Shown(string raw)
    {
        var head = raw.Length > ShownLength ? raw.Substring(0, ShownLength) : raw;
        return new string(head.Select(c => IsShown(c) ? c : '?').ToArray());
    }

    private static bool IsShown(char c) =>
        (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '.' || c == ',';
}
