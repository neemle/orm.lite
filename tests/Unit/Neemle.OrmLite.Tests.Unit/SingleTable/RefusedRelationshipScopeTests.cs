using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORMLITE055 refuses the relationships a family variant declares, and the generator keeps what it refused out of the
// generic foreign key and one-to-one analysis. Only what ORMLITE055 refused is kept out: the judgement of every other
// relationship, including one that is aimed at the same variant, stays as it is outside a family (ORML-123).
public sealed class RefusedRelationshipScopeTests
{
    private const string Family = """
        using Neemle.OrmLite.Nodes;

        [SingleTable("editions", "edition_kind")]
        public abstract class Edition { [Key] public Guid Id { get; set; } }

        [Variant("revision")]
        public sealed class Revision : Edition
        {
            [InverseOneToOne(nameof(global::Fixture.Detail.Revision))] public Detail? Detail { get; set; }
        }

        """;

    [Fact(DisplayName = "a one-to-one aimed at a variant that declares no pairing relationship back to its entity is still judged")]
    public void A_one_to_one_aimed_at_a_variant_without_a_pairing_relationship_back_is_still_judged()
    {
        var run = MappingGenerator.Run(Family + """
            [Table("details")]
            public class Detail
            {
                [Key] public Guid Id { get; set; }
                public Guid? RevisionId { get; set; }

                [OneToOne(nameof(RevisionId), nameof(global::Fixture.Revision.Detail))]
                [ForeignKey("fk_refused_pair", ReferentialAction.Restrict)]
                [OneToOneUnique("uq_refused_pair")]
                public Revision? Revision { get; set; }
            }

            [Table("notes")]
            public class Note
            {
                [Key] public Guid Id { get; set; }
                public Guid? RevisionId { get; set; }

                [OneToOne(nameof(RevisionId), "Detail")]
                [ForeignKey("fk_note_revision", ReferentialAction.Restrict)]
                [OneToOneUnique("uq_note_revision")]
                public Revision? Revision { get; set; }
            }
            """);

        Assert.Equal(["ORMLITE035", "ORMLITE036", "ORMLITE055"], run.Ids.Order(StringComparer.Ordinal));
        Assert.Contains("'Revision' is part of a single-table family", run.Single("ORMLITE055").GetMessage());
        Assert.Contains("'Note.Revision'", run.Single("ORMLITE036").GetMessage());
        Assert.Contains("'notes.Revision'", run.Single("ORMLITE035").GetMessage());
        Assert.DoesNotContain("fk_refused_pair", run.Generated);
        Assert.DoesNotContain("uq_refused_pair", run.Generated);
    }

    [Fact(DisplayName = "a link foreign key on the navigation of a refused one-to-one is still judged")]
    public void A_link_foreign_key_on_the_navigation_of_a_refused_one_to_one_is_still_judged()
    {
        var run = MappingGenerator.Run(Family + """
            [Table("details")]
            public class Detail
            {
                [Key] public Guid Id { get; set; }
                public Guid? RevisionId { get; set; }

                [OneToOne(nameof(RevisionId), nameof(global::Fixture.Revision.Detail))]
                [ForeignKey("fk_refused_pair", ReferentialAction.Restrict)]
                [OneToOneUnique("uq_refused_pair")]
                [LinkForeignKey(LinkForeignKeyEnd.Source, "fk_misplaced_link", ReferentialAction.Cascade)]
                public Revision? Revision { get; set; }
            }
            """);

        Assert.Equal(["ORMLITE035", "ORMLITE055"], run.Ids.Order(StringComparer.Ordinal));
        Assert.Contains("'Revision' is part of a single-table family", run.Single("ORMLITE055").GetMessage());
        Assert.Contains("'details.Revision'", run.Single("ORMLITE035").GetMessage());
        Assert.DoesNotContain("fk_refused_pair", run.Generated);
        Assert.DoesNotContain("uq_refused_pair", run.Generated);
    }

    [Fact(DisplayName = "a refused one-to-one leaves the link foreign key of a many-to-many on the same entity in the schema")]
    public void A_refused_one_to_one_leaves_the_link_foreign_key_of_a_many_to_many_on_the_same_entity()
    {
        var run = MappingGenerator.Run(Family + """
            [Table("labels")]
            public class Label { [Key] public Guid Id { get; set; } }

            [Table("details")]
            public class Detail
            {
                [Key] public Guid Id { get; set; }
                public Guid? RevisionId { get; set; }

                [OneToOne(nameof(RevisionId), nameof(global::Fixture.Revision.Detail))]
                [ForeignKey("fk_refused_pair", ReferentialAction.Restrict)]
                [OneToOneUnique("uq_refused_pair")]
                public Revision? Revision { get; set; }

                [ManyToMany("detail_labels", "detail_id", "label_id")]
                [LinkForeignKey(LinkForeignKeyEnd.Source, "fk_detail_labels_detail", ReferentialAction.Cascade)]
                public System.Collections.Generic.List<Label> Labels { get; set; } = new();
            }
            """);

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE055", error.Id);
        Assert.Equal("Revision", error.Location.SourceTree!.GetText().ToString(error.Location.SourceSpan));
        Assert.Contains("fk_detail_labels_detail", run.Generated);
        Assert.DoesNotContain("fk_refused_pair", run.Generated);
        Assert.DoesNotContain("uq_refused_pair", run.Generated);
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }
}
