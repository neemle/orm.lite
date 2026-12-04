using Xunit;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>
/// §803 reviewer tests of ORML-344: the key a many-to-many link targets must be a column the target entity itself maps
/// as its key. IsMappedKey asks ColumnTypes.Classify, which is not the generator's only column shape: a [JsonColumn]
/// property is mapped as a column (EntityScan.AddColumn with the Json shape) and can be the entity's only key.
/// </summary>
public sealed class JsonKeyLinkAttackTests
{
    [Fact(DisplayName = "ORML-344 a [Key] on a [JsonColumn] property is the column a link targets, not the fallback id")]
    public void A_json_key_is_the_column_a_link_targets()
    {
        var result = Generate.Run("""
            public sealed record Prefs(string Theme);

            [Table("tags")]
            public sealed class Tag
            {
                [Key, JsonColumn] public Prefs Prefs { get; set; } = new("light");

                [Column("id")] public Guid ExternalRef { get; set; }
            }

            [Table("rows")]
            public sealed class Row
            {
                public Guid Id { get; set; }

                [ManyToMany("row_tags", "row_id", "tag_id")]
                public System.Collections.Generic.List<Tag> Tags { get; set; } = new();
            }
            """);

        var flat = result.Flat();

        // The entity's own model says "prefs" is the key column of "tags" (the last flag is the IsKey flag).
        Assert.Contains(".Property(\"Prefs\", \"prefs\", Nodes.ColumnType.Json, false, true", flat);
        // The link must join on that column.
        Assert.Contains(
            ".Link(\"Tags\", \"row_tags\", \"row_id\", \"tag_id\", \"tags\", \"prefs\",", flat);
    }

    [Fact(DisplayName = "ORML-344 a referenced entity whose composite key has a [JsonColumn] part is still composite")]
    public void A_referenced_composite_key_with_a_json_part_is_still_composite()
    {
        var library = Generate.Library("""
            public sealed record Prefs(string Theme);

            [Table("tags")]
            public class Tag
            {
                [Key(Order = 1)] public Guid Id { get; set; }

                [Key(Order = 2), JsonColumn] public Prefs Prefs { get; set; } = new("light");
            }
            """);

        var result = Generate.Run("""
            [Table("rows")]
            public sealed class Row
            {
                public Guid Id { get; set; }

                [ManyToMany("row_tags", "row_id", "tag_id")]
                public System.Collections.Generic.List<Library.Tag> Tags { get; set; } = new();
            }
            """, library);

        // SeveralKeys must hold for an entity of a referenced assembly; a [JsonColumn] key part is a column.
        Assert.Contains(result.Diagnostics, d => d.Id == "ORMLITE026");
    }
}
