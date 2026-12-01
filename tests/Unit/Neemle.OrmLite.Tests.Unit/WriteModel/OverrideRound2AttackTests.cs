// §803 reviewer tests of ORML-262 (FULL, round 2), admitted as written. R2_2 runs. R2_1 and R2_3 are HELD (§803.8): old
// defects (a navigation as the link key; an embedded leaf inheriting [Key]) left as residuals by the round cap waiver, routed
// to ORML-344 and ORML-345. The only edits are this header, the Skip constants and their use; both are allow-listed in
// tests/unit-allowlist.txt.
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

public sealed class OverrideRound2AttackTests
{
    private const string HeldR21 = "HELD (§803.8): ORML-344 owes a link key that is a scalar column";

    private const string HeldR23 = "HELD (§803.8): ORML-345 owes the inherited [Key] of an embedded leaf";

    [Fact(Skip = HeldR21)]
    public void R2_1_Inherited_key_on_navigation_cannot_target_link()
    {
        var result = Generate.Run("""
            [Table("owners")]
            public sealed class Owner
            {
                public Guid Id { get; set; }
            }

            public abstract class Base
            {
                [Key, Column("obsolete")]
                public virtual Owner? Legacy { get; set; }
            }

            [Table("tags")]
            public sealed class Tag : Base
            {
                public override Owner? Legacy { get; set; }
                public Guid? LegacyId { get; set; }
                public Guid Id { get; set; }
            }

            [Table("rows")]
            public sealed class Row
            {
                public Guid Id { get; set; }

                [ManyToMany("row_tags", "row_id", "tag_id")]
                public System.Collections.Generic.List<Tag> Tags
                    { get; set; } = new();
            }
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        // Current EntityMeta selects Legacy and writes "obsolete".
        Assert.Contains(
            ".Link(\"Tags\", \"row_tags\", \"row_id\", \"tag_id\", " +
            "\"tags\", \"id\",",
            result.Flat());
    }

    [Fact]
    public void R2_2_External_mapping_must_reject_inherited_exclusion()
    {
        var result = Generate.Run("""
            public abstract class Base
            {
                [NotAColumn]
                public virtual string Payload { get; set; } = "";
            }

            public sealed class Model : Base
            {
                public Guid Id { get; set; }
                public override string Payload { get; set; } = "";
            }

            [ExternalMapping(typeof(Model), "models")]
            [ExternalColumn("Id", "id", Key = true)]
            [ExternalColumn("Payload", "payload")]
            public static partial class ModelMapping { }
            """);

        Assert.Empty(result.CompileErrors);
        // Current validation accepts this; mapping silently drops Payload.
        Assert.Contains(result.Diagnostics, d => d.Id == "ORMLITE053");
    }

    [Fact(Skip = HeldR23)]
    public void R2_3_Embedded_leaf_must_validate_inherited_key()
    {
        const string source = """
            public abstract class Base
            {
                [Key]
                public virtual long Code { get; set; }
            }

            public sealed class Details : Base
            {
                /*mark*/
                public override long Code { get; set; }
            }

            [Table("rows")]
            public sealed class Row
            {
                public Guid Id { get; set; }

                [Embedded("details")]
                public Details Details { get; set; } = new();
            }
            """;

        var declared = Generate.Run(source.Replace("/*mark*/", "[Key]"));
        Assert.Empty(declared.CompileErrors);
        Assert.Contains(declared.Diagnostics, d => d.Id == "ORMLITE050");

        var inherited = Generate.Run(source.Replace("/*mark*/", ""));
        Assert.Empty(inherited.CompileErrors);
        // Same effective Key attribute must receive the same validation.
        Assert.Contains(inherited.Diagnostics, d => d.Id == "ORMLITE050");
    }
}
