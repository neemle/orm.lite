using System;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>
/// ORML-344 to ORML-347: the attributes in effect on a property (the nearest declaration along the overrides, farther
/// levels only for an Inherited attribute class), the embedded leaf check that reads them, and the key a link or a
/// navigation targets, which is a scalar column and never a navigation.
/// </summary>
public sealed class AttributeResolutionTests
{
    private const string LocalOnly = """
        [AttributeUsage(AttributeTargets.Property, Inherited=false)]
        public sealed class LocalOnlyAttribute : Attribute { }
        """;

    private static T Seam<T>(string name) where T : Delegate =>
        typeof(OrmGenerator).Assembly
            .GetType("Neemle.OrmLite.Generator.SymbolFacts")!
            .GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<T>();

    private static IPropertySymbol Property(MetadataReference reference, string type) =>
        ((CompilationReference)reference).Compilation
            .GetTypeByMetadataName("Library." + type)!
            .GetMembers("P").OfType<IPropertySymbol>().Single();

    [Fact(DisplayName = "ORML-345 an inherited [Column] on an overriding embedded leaf is still accepted and named by the base")]
    public void An_inherited_column_on_an_embedded_leaf_is_accepted()
    {
        var result = Generate.Run("""
            public abstract class Base
            {
                [Column("code_x")]
                public virtual long Code { get; set; }
            }

            public sealed class Details : Base
            {
                public override long Code { get; set; }
            }

            [Table("rows")]
            public sealed class Row
            {
                public Guid Id { get; set; }

                [Embedded("details")]
                public Details Details { get; set; } = new();
            }
            """);

        Assert.Empty(result.CompileErrors);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "ORMLITE050");
        Assert.Contains("details_code_x", result.Flat());
    }

    [Fact(DisplayName = "ORML-344 a [Key] restated on a navigation is no link key, like an inherited one")]
    public void A_declared_key_on_a_navigation_cannot_target_a_link()
    {
        var result = Generate.Run("""
            [Table("owners")]
            public sealed class Owner
            {
                public Guid Id { get; set; }
            }

            [Table("tags")]
            public sealed class Tag
            {
                [Key, Column("obsolete")]
                public Owner? Legacy { get; set; }
                public Guid? LegacyId { get; set; }
                public Guid Id { get; set; }
            }

            [Table("rows")]
            public sealed class Row
            {
                public Guid Id { get; set; }

                [ManyToMany("row_tags", "row_id", "tag_id")]
                public System.Collections.Generic.List<Tag> Tags { get; set; } = new();
            }
            """);

        Assert.Empty(result.CompileErrors);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "ORMLITE026");
        Assert.Contains(
            ".Link(\"Tags\", \"row_tags\", \"row_id\", \"tag_id\", \"tags\", \"id\",", result.Flat());
    }

    [Fact(DisplayName = "ORML-344 a navigation named Id is no key by convention: the link falls back to id")]
    public void A_navigation_named_id_is_no_link_key()
    {
        var library = Generate.Library("""
            [Table("owners")]
            public class Owner { public Guid Id { get; set; } }

            [Table("tags")]
            public class Tag
            {
                [Column("owner_ref")]
                public Owner? Id { get; set; }
                public string Name { get; set; } = "";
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

        // The library entity has no generated companion in this fixture, so its own reference does not compile: not judged here.
        Assert.Contains(
            ".Link(\"Tags\", \"row_tags\", \"row_id\", \"tag_id\", \"tags\", \"id\",", result.Flat());
        Assert.DoesNotContain("owner_ref", result.Flat());
    }

    [Fact(DisplayName = "ORML-344 a [Key] navigation beside a scalar [Key] does not make the entity composite")]
    public void A_navigation_key_beside_a_scalar_key_is_not_composite()
    {
        var library = Generate.Library("""
            [Table("owners")]
            public class Owner { public Guid Id { get; set; } }

            [Table("tags")]
            public class Tag
            {
                [Key]
                public Guid Id { get; set; }

                [Key, Column("obsolete")]
                public Owner? Legacy { get; set; }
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

        // The library entity has no generated companion in this fixture, so its own reference does not compile: not judged here.
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "ORMLITE026");
        Assert.Contains(
            ".Link(\"Tags\", \"row_tags\", \"row_id\", \"tag_id\", \"tags\", \"id\",", result.Flat());
    }

    [Fact(DisplayName = "ORML-347 an Inherited=false attribute declared on the override itself is found there")]
    public void A_non_inheritable_attribute_on_the_override_itself_counts()
    {
        var library = Generate.Library(LocalOnly + """
            public class Base
            {
                public virtual int P { get; set; }
            }
            public class Row : Base
            {
                [LocalOnly]
                public override int P { get; set; }
            }
            """);
        var has = Seam<Func<ISymbol, string, bool>>("HasAttr");

        Assert.False(has(Property(library, "Base"), "Library.LocalOnlyAttribute"));
        Assert.True(has(Property(library, "Row"), "Library.LocalOnlyAttribute"));
    }

    [Fact(DisplayName = "ORML-347 a middle level that declares an Inherited=false attribute does not hand the base's one on")]
    public void A_middle_level_does_not_resurrect_a_non_inheritable_attribute()
    {
        var library = Generate.Library(LocalOnly + """
            public class Base
            {
                [LocalOnly]
                public virtual int P { get; set; }
            }
            public class Mid : Base
            {
                [LocalOnly]
                public override int P { get; set; }
            }
            public class Row : Mid
            {
                public override int P { get; set; }
            }
            """);
        var has = Seam<Func<ISymbol, string, bool>>("HasAttr");

        Assert.True(has(Property(library, "Mid"), "Library.LocalOnlyAttribute"));
        Assert.False(has(Property(library, "Row"), "Library.LocalOnlyAttribute"));
    }

    [Fact(DisplayName = "ORML-347 an attribute class without AttributeUsage is inherited through an override, nearest declaration first")]
    public void A_default_attribute_is_inherited_and_the_nearest_declaration_wins()
    {
        var library = Generate.Library("""
            public sealed class PlainAttribute : Attribute { public PlainAttribute(string v) { V = v; } public string V { get; } }
            public class Base
            {
                [Plain("base")]
                public virtual int P { get; set; }
            }
            public class Mid : Base
            {
                [Plain("mid")]
                public override int P { get; set; }
            }
            public class Row : Mid
            {
                public override int P { get; set; }
            }
            """);
        var attrs = Seam<Func<ISymbol, string, System.Collections.Generic.IEnumerable<AttributeData>>>("AttrsOf");

        var found = attrs(Property(library, "Row"), "Library.PlainAttribute").ToArray();

        Assert.Equal("mid", Assert.Single(found).ConstructorArguments[0].Value);
    }

    [Fact(DisplayName = "ORML-344 a [Key, JsonColumn] property inherited through an override is still the column a link targets")]
    public void An_inherited_json_key_is_the_column_a_link_targets()
    {
        var result = Generate.Run("""
            public sealed record Prefs(string Theme);

            public abstract class Base
            {
                [Key, JsonColumn]
                public virtual Prefs Prefs { get; set; } = new("light");
            }

            [Table("tags")]
            public sealed class Tag : Base
            {
                [Column("id")] public Guid ExternalRef { get; set; }

                public override Prefs Prefs { get; set; } = new("dark");
            }

            [Table("rows")]
            public sealed class Row
            {
                public Guid Id { get; set; }

                [ManyToMany("row_tags", "row_id", "tag_id")]
                public System.Collections.Generic.List<Tag> Tags { get; set; } = new();
            }
            """);

        Assert.Contains(
            ".Link(\"Tags\", \"row_tags\", \"row_id\", \"tag_id\", \"tags\", \"prefs\",", result.Flat());
    }
}
