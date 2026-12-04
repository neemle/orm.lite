namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-352 (AC-3, ORML-263): two properties of one entity on one column (SharedColumnIssues) in a real consumer build.
// Both properties are reported (ORMLITE023). A property declared in the entity's own assembly is reported at the property;
// one inherited from a base class of another assembly (a library the consumer references) has a location the consumer's
// compilation rejects, so its finding stands at the entity.
public sealed class SharedColumnBuildTests
{
    private const string Library = """
        public class Base
        {
            public string Name { get; set; } = "";
        }
        """;

    private const string Source = """
        [Table("shared_own")]
        public class OwnClash
        {
            public Guid Id { get; set; }

            [Column("title")] public string /*@*/First { get; set; } = "";

            [Column("TITLE")] public string /*@*/Second { get; set; } = "";
        }

        [Table("shared_inherited")]
        public class /*@*/InheritedClash : global::Library.Base
        {
            public Guid Id { get; set; }

            [Column("name")] public string /*@*/Other { get; set; } = "";
        }
        """;

    [SkippableFact(DisplayName = "ORML-352 AC-3 two properties on one column fail the consumer build with ORMLITE023 for each, at the property, or at the entity for one inherited from another assembly")]
    public void Two_properties_on_one_column_fail_the_consumer_build()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Source, Library).AssertRefused(
            "ORMLITE023",
            "'OwnClash.First' cannot be handled by the generated code: its column 'title' is also the column of 'Second'",
            "'OwnClash.Second' cannot be handled by the generated code: its column 'TITLE' is also the column of 'First'",
            "'InheritedClash.Name' cannot be handled by the generated code: its column 'name' is also the column of 'Other'",
            "'InheritedClash.Other' cannot be handled by the generated code: its column 'name' is also the column of 'Name'");
    }
}
