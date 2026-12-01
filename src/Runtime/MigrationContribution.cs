#nullable enable
using System;
using System.Collections.Generic;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public readonly record struct MigrationContribution(
    string Version,
    Reversibility Reversibility,
    Func<ISqlProvider, IReadOnlyList<string>> Render,
    Action<MigrationBuilder>? Down)
{
    private readonly Func<ISqlProvider, IReadOnlyList<Node>>? _nodes;

    // The operations. Assigning them drops a Plan assigned before, so of the two the one assigned last is what runs: a
    // consumer's `contribution with { Nodes = ... }` still decides what the migration does, as it did before Plan existed.
    public Func<ISqlProvider, IReadOnlyList<Node>>? Nodes
    {
        get => _nodes;
        init
        {
            _nodes = value;
            Plan = null;
        }
    }

    // What the migration does and what it asks of its unit, from ONE invocation of whatever declares them, so a runner
    // that needs both never runs the declaration twice. Null means only Nodes is known and the unit asks for nothing.
    public Func<ISqlProvider, (IReadOnlyList<Node> Nodes, MigrationOptions Options)>? Plan { get; init; }

    public static MigrationContribution Of(
        string version, Reversibility reversibility, IReadOnlyList<Node> plan, Action<MigrationBuilder>? down = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new(version, Declared(reversibility), provider => DdlCompiler.Render(plan, provider), down)
        {
            Nodes = _ => plan,
        };
    }

    // The same, for a migration whose unit asks for a lock timeout or a statement timeout. A value the engines cannot
    // hold is refused here, naming the version.
    public static MigrationContribution Of(
        string version, Reversibility reversibility, IReadOnlyList<Node> plan, MigrationOptions options,
        Action<MigrationBuilder>? down = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validated(version);
        return Of(version, reversibility, plan, down) with { Plan = _ => (plan, options) };
    }

    public static MigrationContribution For<TMigration>(string version, Reversibility reversibility, bool overridesDown)
        where TMigration : Migration, new() =>
        new(
            version,
            Declared(reversibility),
            static provider =>
            {
                var builder = new MigrationBuilder(provider);
                new TMigration().Up(builder);
                return builder.Render(provider);
            },
            overridesDown && reversibility != Reversibility.Irreversible ? static b => new TMigration().Down(b) : null)
        {
            Nodes = static provider => PlanOf<TMigration>(provider).Nodes,
            Plan = PlanOf<TMigration>,
        };

    private static (IReadOnlyList<Node> Nodes, MigrationOptions Options) PlanOf<TMigration>(ISqlProvider provider)
        where TMigration : Migration, new()
    {
        var builder = new MigrationBuilder(provider);
        new TMigration().Up(builder);
        return (builder.Nodes, builder.Options);
    }

    internal void Require()
    {
        if (string.IsNullOrWhiteSpace(Version))
            throw new InvalidOperationException(
                "a migration contribution has no Version; a default MigrationContribution is not a migration.");
        if (Render is null)
            throw new InvalidOperationException($"migration {Version} has no Render, so it has nothing to run.");
        if (!Enum.IsDefined(Reversibility))
            throw new InvalidOperationException(UndefinedMessage(Version, Reversibility));
    }

    private static Reversibility Declared(Reversibility reversibility) =>
        Enum.IsDefined(reversibility)
            ? reversibility
            : throw new ArgumentOutOfRangeException(
                nameof(reversibility), reversibility, UndefinedMessage("(unnamed)", reversibility));

    private static string UndefinedMessage(string version, Reversibility value) =>
        $"migration {version} declares Reversibility value {(int)value}, which is not a named member of "
        + "Neemle.OrmLite.Reversibility; declare Reversibility.Reversible or Reversibility.Irreversible. "
        + "Nothing was executed.";
}
