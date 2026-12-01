#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// What one migration asks of the unit that applies it: how long the unit may wait for a lock and how long any one of its
/// statements may run. Both are optional and typed; neither takes SQL text. The runner applies them to that unit only
/// and puts everything back when the unit ends, so the next unit starts as it would have without them. A migration
/// declares them on its builder (<see cref="MigrationBuilder.LockTimeout"/>, <see cref="MigrationBuilder.StatementTimeout"/>);
/// <see cref="MigrationContribution.Of(string, Reversibility, IReadOnlyList{Node}, MigrationOptions, Action{MigrationBuilder})"/> takes them for an explicit list of operations.
/// </summary>
/// <remarks>
/// A value must be greater than zero and at most <see cref="Longest"/> (what both engines can hold, in milliseconds).
/// The driver's command timeout is whole seconds, so <see cref="StatementSeconds"/> and <see cref="LockSeconds"/> round up;
/// PostgreSQL's own settings keep the milliseconds of <see cref="StatementMilliseconds"/> and <see cref="LockMilliseconds"/>.
/// </remarks>
public sealed record MigrationOptions(TimeSpan? LockTimeout = null, TimeSpan? StatementTimeout = null)
{
    /// <summary>The longest timeout either engine can hold: 2147483647 milliseconds.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromTicks(int.MaxValue * TimeSpan.TicksPerMillisecond);

    /// <summary>A migration with no options: the unit runs exactly as a unit always did.</summary>
    public static readonly MigrationOptions None = new();

    public bool IsEmpty => LockTimeout is null && StatementTimeout is null;

    public int? LockMilliseconds => Milliseconds(LockTimeout);

    public int? StatementMilliseconds => Milliseconds(StatementTimeout);

    public int? LockSeconds => Seconds(LockTimeout);

    public int? StatementSeconds => Seconds(StatementTimeout);

    /// <summary>
    /// Refuses a zero, a negative and an unrepresentable value, naming the option, the value and, when it is known, the
    /// migration. Returns this instance.
    /// </summary>
    public MigrationOptions Validated(string? version = null)
    {
        if (LockTimeout is { } wait) Check(nameof(LockTimeout), wait, version);
        if (StatementTimeout is { } run) Check(nameof(StatementTimeout), run, version);
        return this;
    }

    internal static TimeSpan Check(string option, TimeSpan value, string? version = null) =>
        value > TimeSpan.Zero && value <= Longest ? value : throw Refusal(option, value, version);

    internal static ArgumentOutOfRangeException Refusal(string option, TimeSpan value, string? version) =>
        new(
            option, value,
            (version is null ? "" : $"migration {version}: ")
            + $"{option} must be greater than zero and at most {int.MaxValue.ToString(CultureInfo.InvariantCulture)} milliseconds, "
            + $"not {value}; leave it undeclared for no limit. Nothing was executed.");

    // Whether a refusal is one of Check's, raised by a migration's builder before the migration was named.
    internal static bool Declares(ArgumentOutOfRangeException refusal) =>
        refusal.ParamName is nameof(LockTimeout) or nameof(StatementTimeout) && refusal.ActualValue is TimeSpan;

    private static int? Milliseconds(TimeSpan? value) =>
        value is { Ticks: var ticks } ? (int)Math.Min(int.MaxValue, Ceiling(ticks, TimeSpan.TicksPerMillisecond)) : null;

    private static int? Seconds(TimeSpan? value) =>
        value is { Ticks: var ticks } ? (int)Math.Min(int.MaxValue, Ceiling(ticks, TimeSpan.TicksPerSecond)) : null;

    private static long Ceiling(long ticks, long unit) => ticks / unit + (ticks % unit == 0 ? 0 : 1);
}
