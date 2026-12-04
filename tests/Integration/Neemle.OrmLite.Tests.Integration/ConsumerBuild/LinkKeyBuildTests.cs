namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-352 (AC-2): the key a many-to-many link targets when the other entity marks no [Key] (EntityScan.EntityMeta), in a
// real consumer build. The property named Id is the key by convention when it is a scalar column that is not left out of
// the model, and the link falls back to the column id otherwise (an Id that is [NotAColumn], and an Id that is a
// navigation). The build is clean, each link names the column the rule picks, and the generated Add and Remove members
// take the other key as the type the rule picks (the Id's own type, Guid when there is none).
public sealed class LinkKeyBuildTests
{
    private const string Source = """
        [Table("owners")]
        public class Owner
        {
            public Guid Id { get; set; }
        }

        [Table("by_name")]
        public class ByConvention
        {
            public string Name { get; set; } = "";

            [Column("tag_pk")] public Guid Id { get; set; }
        }

        [Table("left_out")]
        public class LeftOut
        {
            public string Name { get; set; } = "";

            [NotAColumn, Column("left_pk")] public Guid Id { get; set; }
        }

        [Table("nav_id")]
        public class NavigationId
        {
            public string Name { get; set; } = "";

            public Guid? OwnerRef { get; set; }

            [Reference("OwnerRef"), Column("owner_ref")] public Owner? Id { get; set; }
        }

        [Table("by_number")]
        public class ByNumber
        {
            public string Name { get; set; } = "";

            public long Id { get; set; }
        }

        [Table("rows")]
        public class Row
        {
            public Guid Id { get; set; }

            [ManyToMany("row_conv", "row_id", "tag_id")]
            public List<ByConvention> Conventional { get; set; } = new();

            [ManyToMany("row_left", "row_id", "tag_id")]
            public List<LeftOut> Left { get; set; } = new();

            [ManyToMany("row_nav", "row_id", "tag_id")]
            public List<NavigationId> Navigated { get; set; } = new();

            [ManyToMany("row_num", "row_id", "tag_id")]
            public List<ByNumber> Numbered { get; set; } = new();
        }
        """;

    [SkippableFact(DisplayName = "ORML-352 AC-2 a many-to-many to an entity with no [Key] links to its scalar property Id, and to the column id when that Id is [NotAColumn] or a navigation")]
    public void The_link_key_follows_the_convention_in_the_consumer_build()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Source);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        var generated = System.Text.RegularExpressions.Regex.Replace(result.ReadGeneratedSources(), @"\s+", "");
        Assert.Contains(".Link(\"Conventional\",\"row_conv\",\"row_id\",\"tag_id\",\"by_name\",\"tag_pk\",", generated);
        Assert.Contains(".Link(\"Left\",\"row_left\",\"row_id\",\"tag_id\",\"left_out\",\"id\",", generated);
        Assert.Contains(".Link(\"Navigated\",\"row_nav\",\"row_id\",\"tag_id\",\"nav_id\",\"id\",", generated);
        Assert.Contains(".Link(\"Numbered\",\"row_num\",\"row_id\",\"tag_id\",\"by_number\",\"id\",", generated);

        // The key's CLR type reaches the public API as the type of the parameter otherId: the scalar Id's own type when
        // the rule finds a key (Guid, long), the Guid fallback when it finds none.
        var sources = result.ReadGeneratedSources();
        foreach (var (navigation, type) in new[]
            { ("Conventional", "global::System.Guid"), ("Left", "global::System.Guid"),
                ("Navigated", "global::System.Guid"), ("Numbered", "long") })
            foreach (var verb in new[] { "Add", "Remove" })
                Assert.Matches(
                    @"Task " + verb + navigation + @"Async\([^)]*" + System.Text.RegularExpressions.Regex.Escape(type) + @"\s+otherId\)", sources);
    }
}
