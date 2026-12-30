using System.Reflection;
using Neemle.OrmLite.Tests.Orphans;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

internal static class OrphanSafetyFixture
{
    internal static readonly Lazy<Task<Assembly>> Compiled = new(() =>
        SdkFixtureCompiler.CompileFixture(Source, "OrphanSafetyConsumer"));

    private const string Source = OrphanSafetySource.Source + """


        [Table("u1_partial_scalar")]
        public sealed partial class PartialScalar
        {
            [Key] public Guid Id { get; set; }
            public partial string Name { get; set; }
        }
        public sealed partial class PartialScalar
        {
            public partial string Name { get { Witness.Scalar++; return "partial"; } set { } }
        }
        [Table("u1_partial_nav")]
        public sealed partial class PartialNavigation
        {
            [Key] public Guid Id { get; set; }
            [Reference(nameof(PartialChild.ParentId))]
            public partial List<PartialChild> Children { get; set; }
        }
        public sealed partial class PartialNavigation
        {
            public partial List<PartialChild> Children
            { get { Witness.Navigation++; return new(); } set { } }
        }
        [Table("u1_partial_child")]
        public sealed class PartialChild
        {
            [Key] public Guid Id { get; set; }
            public Guid ParentId { get; set; }
            [ForeignKey("fk_partial", ReferentialAction.Cascade)]
            public PartialNavigation? Parent { get; set; }
        }
        """;
}
