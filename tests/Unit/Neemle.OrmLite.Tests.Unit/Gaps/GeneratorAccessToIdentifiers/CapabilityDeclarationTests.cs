namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// ORMLITE015: what each declaration of an entity needs from a provider.
public sealed class CapabilityDeclarationTests
{
    [Fact(DisplayName = "every document column kind and a decimal column name the capability they need")]
    public void Each_column_kind_names_its_capability()
    {
        const string source = Slice.Usings + """
            [Table("docs")] public class Doc
            {
                public System.Guid Id { get; set; }
                public Jsonb Raw { get; set; }
                public CustomFields Extra { get; set; } = new();
                [JsonColumn] public Body Content { get; set; } = new();
                public decimal Price { get; set; }
            }
            public sealed class Body { public string Text { get; set; } = ""; }
            """;

        var run = Generate(source, Capability.JsonDocument, Capability.ExactDecimal);

        var at = Slice.At(source, "class ", "Doc");
        Slice.Same(
            [
                Refused(at, "Doc", "the Jsonb property 'Raw'", "JsonDocument"),
                Refused(at, "Doc", "the CustomFields property 'Extra'", "JsonDocument"),
                Refused(at, "Doc", "the [JsonColumn] property 'Content'", "JsonDocument"),
                Refused(at, "Doc", "the decimal property 'Price'", "ExactDecimal"),
            ],
            run.Diagnostics);
    }

    [Fact(DisplayName = "a managed table's live-only index needs two capabilities and an unmanaged one needs none")]
    public void Only_a_managed_table_needs_a_capability_for_its_indexes()
    {
        const string source = Slice.Usings + """
            [Table("reports", Managed = false)] [SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
            public class Report
            {
                public System.Guid Id { get; set; }
                public System.DateTime? DeletedAt { get; set; }
                [Index(LiveOnly = true, Unique = true)] public string Code { get; set; } = "";
            }
            [Table("managed")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
            public class Kept
            {
                public System.Guid Id { get; set; }
                public System.DateTime? DeletedAt { get; set; }
                [Index(Unique = true, LiveOnly = true)] public string Code { get; set; } = "";
            }
            """;

        var run = Generate(source, Capability.PartialIndex, Capability.CatalogGuard);

        Slice.Same(
            [
                Refused(
                    Slice.At(source, "class ", "Kept"), "Kept",
                    "indexes (the generated reconcile checks the catalog)", "CatalogGuard"),
                Refused(
                    Slice.At(source, "[", "Index(Unique = true, LiveOnly = true)"), "Kept",
                    "the LiveOnly index 'ix_managed_code_live'", "PartialIndex"),
            ],
            run.Diagnostics);
    }

    private static Outcome Generate(string source, params Capability[] refused) => Slice.Generate(
        Slice.Compilation(source), [Slice.Manifest("review", refused)], [("OrmLiteProviders", "review")]);

    private static string Refused(string at, string entity, string what, string capability) => Slice.Error(
        at, "ORMLITE015",
        "'" + entity + "' declares " + what + ", which needs the " + capability + " capability; provider 'review' does "
        + "not support it. Remove the declaration or take 'review' out of OrmLiteProviders.");
}
