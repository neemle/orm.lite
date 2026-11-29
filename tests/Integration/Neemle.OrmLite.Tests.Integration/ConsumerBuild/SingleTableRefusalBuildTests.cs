namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// Each refusal of a single-table family (SingleTableReader) as a package consumer meets it: the packed generator runs
// inside the compiler of a real `dotnet build`, which fails with the one ORMLITE error at the fixture's own token and
// writes no assembly (TL ruling f6938f06, section 2b). The Unit tier asserts the same refusals as Diagnostic objects of an
// in-memory driver; the fixtures here are this tier's own.
public sealed class SingleTableRefusalBuildTests
{
    [SkippableFact]
    public void A_variant_that_maps_an_override_otherwise_than_its_root_fails_the_consumer_build()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        ConsumerBuild.Build("""
            using Neemle.OrmLite;

            namespace Consumer;

            [SingleTable("remap_family", "kind")]
            public abstract class Root
            {
                public Guid Id { get; set; }

                public virtual string Text { get; set; } = "";
            }

            [Variant("a")]
            public sealed class /*@*/Remapping : Root
            {
                [Column("other_text")] public override string Text { get; set; } = "";
            }
            """).AssertRefused("ORMLITE055", "maps 'Text' otherwise than its root 'Root'");
    }
}
