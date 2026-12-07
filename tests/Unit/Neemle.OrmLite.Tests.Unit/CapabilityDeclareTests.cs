using System.Reflection;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-412 S7 on the Unit tier: a provider states the level of every capability (CapabilitySet.Declare), there is no
// default level, and a capability that is added later is a construction error for a provider that does not state it.
public sealed class CapabilityDeclareTests
{
    private static (Capability Capability, Support Level)[] All(Support level = Support.Native) =>
        [.. Enum.GetValues<Capability>().Select(c => (c, level))];

    public static TheoryData<Capability> Each() => [.. Enum.GetValues<Capability>()];

    [Theory(DisplayName = "S7 AC1 a declaration that leaves one capability out is refused and names exactly that capability")]
    [MemberData(nameof(Each))]
    public void A_missing_capability_is_named(Capability omitted)
    {
        var levels = All().Where(l => l.Capability != omitted).ToArray();

        var refusal = Assert.Throws<ArgumentException>(() => CapabilitySet.Declare(levels));

        Assert.Equal("levels", refusal.ParamName);
        Assert.Contains("missing: " + omitted + ".", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S7 AC1 several missing capabilities are named together, in the order of the enum")]
    public void Several_missing_are_named_together()
    {
        var left = new[] { Capability.GeneratedUuid, Capability.PartialIndex, Capability.Upsert };
        var levels = All().Where(l => !left.Contains(l.Capability)).ToArray();

        var refusal = Assert.Throws<ArgumentException>(() => CapabilitySet.Declare(levels));

        Assert.Contains("missing: PartialIndex, Upsert, GeneratedUuid.", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S7 AC1 an empty declaration names every capability")]
    public void Empty_names_everything()
    {
        var refusal = Assert.Throws<ArgumentException>(() => CapabilitySet.Declare());

        var named = string.Join(", ", Enum.GetValues<Capability>());
        Assert.Contains("missing: " + named + ".", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S7 AC1 a capability stated twice is refused, even at the same level")]
    public void Duplicate_is_refused()
    {
        var refusal = Assert.Throws<ArgumentException>(() =>
            CapabilitySet.Declare([.. All(), (Capability.RowLock, Support.Native)]));

        Assert.Contains("RowLock is declared twice", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S7 AC1 an undefined capability and an undefined level are refused")]
    public void Undefined_values_are_refused()
    {
        var capability = Assert.Throws<ArgumentException>(() =>
            CapabilitySet.Declare([.. All(), ((Capability)999, Support.Native)]));
        var level = Assert.Throws<ArgumentException>(() =>
            CapabilitySet.Declare([.. All().Where(l => l.Capability != Capability.Upsert), (Capability.Upsert, (Support)9)]));

        Assert.Contains("999 is not a Capability", capability.Message, StringComparison.Ordinal);
        Assert.Contains("9 is not a Support level", level.Message, StringComparison.Ordinal);
        Assert.Contains("Upsert", level.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S7 AC1 a null declaration is an ArgumentNullException")]
    public void Null_is_refused() =>
        Assert.Equal("levels", Assert.Throws<ArgumentNullException>(() => CapabilitySet.Declare(null!)).ParamName);

    [Fact(DisplayName = "S7 AC1 the declared levels are the levels the set answers, the manifest lists them in enum order, and With and the limit still work")]
    public void The_set_answers_what_was_declared()
    {
        var levels = Enum.GetValues<Capability>().Select((c, i) => (c, (Support)(i % 3))).ToArray();

        var set = CapabilitySet.Declare(levels).WithMaxIdentifierBytes(12).With(Capability.Upsert, Support.None);

        foreach (var (capability, level) in levels.Where(l => l.c != Capability.Upsert)) Assert.Equal(level, set.Of(capability));
        Assert.Equal(Support.None, set.Of(Capability.Upsert));
        Assert.Equal(12, set.MaxIdentifierBytes);
        Assert.Equal(Enum.GetValues<Capability>().Select(c => c + "=" + set.Of(c)).Append("MaxIdentifierBytes=12"), set.Manifest());
        Assert.Null(CapabilitySet.Declare(levels).MaxIdentifierBytes);
    }

    [Fact(DisplayName = "S7 AC1 With refuses an undefined capability and an undefined level, as Declare does")]
    public void With_refuses_undefined_values()
    {
        var set = CapabilitySet.Declare(All());

        var capability = Assert.Throws<ArgumentException>(() => set.With((Capability)999, Support.None));
        var level = Assert.Throws<ArgumentException>(() => set.With(Capability.Upsert, (Support)9));

        Assert.Equal("capability", capability.ParamName);
        Assert.Equal("level", level.ParamName);
        Assert.Equal(Support.Native, set.Of(Capability.Upsert));

        // The same words as Declare uses for the same fault (only the parameter it names differs).
        var declared = Assert.Throws<ArgumentException>(() =>
            CapabilitySet.Declare([.. All().Where(l => l.Capability != Capability.Upsert), (Capability.Upsert, (Support)9)]));
        Assert.Equal(Text(declared), Text(level));
        var declaredCapability = Assert.Throws<ArgumentException>(() =>
            CapabilitySet.Declare([.. All(), ((Capability)999, Support.Native)]));
        Assert.Equal(Text(declaredCapability), Text(capability));
    }

    // The message without the "(Parameter 'x')" suffix the framework appends.
    private static string Text(ArgumentException refusal) =>
        refusal.Message[..refusal.Message.IndexOf(" (Parameter", StringComparison.Ordinal)];

    [Fact(DisplayName = "S7 AC2 the only public static member of CapabilitySet that returns a set is Declare: no Everything, no Nothing")]
    public void Declare_is_the_only_way_in()
    {
        var factories = typeof(CapabilitySet)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(m => m.ReturnType == typeof(CapabilitySet))
            .Select(m => m.Name);

        Assert.Equal(["Declare"], factories);
        Assert.Empty(typeof(CapabilitySet).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
    }

    [Fact(DisplayName = "S7 AC3 the test helper builds a set at one level for every capability")]
    public void The_helper_covers_the_enum()
    {
        Assert.All(Enum.GetValues<Capability>(), c => Assert.Equal(Support.Emulated, TestCapabilities.All(Support.Emulated).Of(c)));
        Assert.All(Enum.GetValues<Capability>(), c => Assert.Equal(Support.None, TestCapabilities.None().Of(c)));
    }
}
