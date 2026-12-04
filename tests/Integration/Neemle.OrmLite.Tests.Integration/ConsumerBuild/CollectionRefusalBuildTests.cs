namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-352 (AC-3, ORML-178): the collection navigations the generator refuses (CollectionShape.Refusal, ORMLITE023) in a
// real consumer build: a view element with or without [Reference], a shape that is not a List, IList or IReadOnlyList, a
// single-table family member and a plain class as the element. Each is an error at the property, and the properties
// that are not refused (an entity element, a text, an entity that is itself enumerable) add none.
public sealed class CollectionRefusalBuildTests
{
    private const string Source = """
        [Table("kc_children")] public class Child { public Guid Id { get; set; } public Guid OwnerId { get; set; } }

        public class Plain { public Guid Id { get; set; } public Guid OwnerId { get; set; } }

        [View("kc_view")] public class Vw { [Key] public Guid Id { get; set; } public Guid OwnerId { get; set; } }

        [SingleTable("kc_family", "kind")] public abstract class R { public Guid Id { get; set; } public Guid OwnerId { get; set; } }

        [Variant("a")] public sealed class A : R { }

        [Table("kc_bags")] public class Bag : List<int> { public Guid Id { get; set; } }

        [Table("kc_owners")]
        public class Owner
        {
            public Guid Id { get; set; }

            [Reference("OwnerId")] public List<Vw> /*@*/KeyedViews { get; set; } = null!;

            public List<Vw> /*@*/BareViews { get; set; } = null!;

            [Reference("OwnerId")] public ICollection<Child> /*@*/Collected { get; set; } = null!;

            [Reference("OwnerId")] public Dictionary<Guid, Child> /*@*/Mapped { get; set; } = null!;

            [Reference("OwnerId")] public List<Plain> /*@*/Plains { get; set; } = null!;

            [Reference("OwnerId")] public IList<int> /*@*/Numbers { get; set; } = null!;

            [Reference("OwnerId")] public List<R> /*@*/Roots { get; set; } = null!;

            [Reference("OwnerId")] public IReadOnlyList<A> /*@*/Variants { get; set; } = null!;

            [Reference("OwnerId")] public List<Child> Children { get; set; } = null!;

            [Reference("OwnerId")] public IList<Child> Listed { get; set; } = null!;

            [Reference("OwnerId")] public IReadOnlyList<Child> ReadOnlyChildren { get; set; } = null!;
        }

        [Table("kc_bag_notes")]
        public class BagNote
        {
            public Guid Id { get; set; }

            public Guid BagKey { get; set; }

            [Reference("BagKey")] public Bag? Bag { get; set; }
        }
        """;

    [SkippableFact(DisplayName = "ORML-352 AC-3 a collection navigation the generator cannot load fails the consumer build with ORMLITE023 at the property, and the loadable ones do not")]
    public void An_unloadable_collection_navigation_fails_the_consumer_build()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Source);

        result.AssertRefused(
            "ORMLITE023",
            "'Owner.KeyedViews' cannot be handled by the generated code: its element type 'Vw' is a view",
            "'Owner.BareViews' cannot be handled by the generated code: its element type 'Vw' is a view",
            "'Owner.Collected' cannot be handled by the generated code: its type 'ICollection<Child>' is not a List<T>",
            "'Owner.Mapped' cannot be handled by the generated code: its type 'Dictionary<Guid, Child>' is not a List<T>",
            "'Owner.Plains' cannot be handled by the generated code: its element type 'Plain' is not a [Table] entity",
            "'Owner.Numbers' cannot be handled by the generated code: its element type 'int' is not a [Table] entity",
            "'Owner.Roots' cannot be handled by the generated code: its element type 'R' is not a [Table] entity (it belongs to a single-table family",
            "'Owner.Variants' cannot be handled by the generated code: its element type 'A' is not a [Table] entity (it belongs to a single-table family");
    }
}
