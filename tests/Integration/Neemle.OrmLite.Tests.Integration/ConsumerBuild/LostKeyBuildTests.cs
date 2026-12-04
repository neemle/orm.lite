namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-352 (AC-2): KeyLoss.ReasonOf in the compiler of a real consumer build. A [Key] property the generator cannot map
// (not public, no getter, no setter) is ORMLITE023 at the property, whichever way it is unmappable; a property that is
// unmappable but no lost key (static, not a [Key], or left out with [NotAColumn]) is skipped without an error. Each case
// of the second kind would be an error if its operand of the guard condition were not there, so the build reports exactly
// the seven refusals of the first kind and nothing for the second. The indexer operand of that condition has no case
// here: an indexer never reaches the entity scan's property visit (it only passes its mark check), so the operand cannot
// be taken from a consumer's compile.
public sealed class LostKeyBuildTests
{
    private const string Source = """
        [Table("lost_keys")]
        public class LostKeys
        {
            [Key] public Guid Id { get; set; }

            [Key] private Guid /*@*/Hidden { get; set; }

            [Key] protected Guid /*@*/Guarded { get; set; }

            [Key] internal Guid /*@*/Inside { get; set; }

            [Key] protected internal Guid /*@*/Either { get; set; }

            [Key] private protected Guid /*@*/Both { get; set; }

            [Key] public Guid /*@*/WriteOnly { set { } }

            [Key] public Guid /*@*/ReadOnly { get; }

            [Key] private static Guid StaticKey { get; set; }

            public string Note { get; } = "";

            [Key, NotAColumn] public Guid Gone { get; }

            public static int Counter { get; set; }
        }
        """;

    [SkippableFact(DisplayName = "ORML-352 AC-2 a [Key] the generator cannot map is ORMLITE023 at the property in each way it can be unmappable, and an unmappable property that is no lost key is skipped")]
    public void A_lost_key_fails_the_consumer_build_and_other_unmappable_properties_do_not()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Source).AssertRefused(
            "ORMLITE023",
            "Property 'LostKeys.Hidden' cannot be handled by the generated code: it is a [Key] but it is declared private and only public properties are mapped",
            "Property 'LostKeys.Guarded' cannot be handled by the generated code: it is a [Key] but it is declared protected and only public properties are mapped",
            "Property 'LostKeys.Inside' cannot be handled by the generated code: it is a [Key] but it is declared internal and only public properties are mapped",
            "Property 'LostKeys.Either' cannot be handled by the generated code: it is a [Key] but it is declared protected internal and only public properties are mapped",
            "Property 'LostKeys.Both' cannot be handled by the generated code: it is a [Key] but it is declared private protected and only public properties are mapped",
            "Property 'LostKeys.WriteOnly' cannot be handled by the generated code: it is a [Key] but it has no get accessor",
            "Property 'LostKeys.ReadOnly' cannot be handled by the generated code: it is a [Key] but it has no set accessor");
    }
}
