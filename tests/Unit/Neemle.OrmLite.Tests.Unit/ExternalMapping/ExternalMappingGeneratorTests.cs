using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ExternalMapping;

public sealed class ExternalMappingGeneratorTests
{
    private const string Model = """
        public class Contact
        {
            public Guid ContactId { get; set; }
            public Guid Id { get; set; }
            public string Name { get; set; } = "";
            public int? Age { get; set; }
            public string Note { get; set; } = "";
        }

        [ExternalMapping(typeof(Contact), "contacts")]
        [ExternalColumn(nameof(Contact.ContactId), "contact_id", Key = true)]
        [ExternalColumn(nameof(Contact.Id), "legacy_id")]
        [ExternalColumn(nameof(Contact.Name), "full_name")]
        [ExternalColumn(nameof(Contact.Age), "age")]
        public static partial class ContactMap { }
        """;

    private static readonly MappingGenerator Run = MappingGenerator.Run(Model);

    [Fact(DisplayName = "an attribute-free model gets the same repository and descriptor as an attributed one, its columns renamed")]
    public void The_model_gets_the_ordinary_api()
    {
        var api = new GeneratedApi(Run.Load(), "Contact");

        Assert.Equal("contacts", api.Descriptor.Table);
        Assert.Equal(
            [("ContactId", "contact_id", true), ("Id", "legacy_id", false), ("Name", "full_name", false), ("Age", "age", false)],
            api.Descriptor.Columns.Select(c => (c.Property, c.Column, c.Key)).ToArray());
        Assert.Contains("public static async global::System.Threading.Tasks.Task<int> DeleteAsync", Run.Generated);
    }

    [Fact(DisplayName = "the marker class receives the repository members, sharing the model repository's descriptor")]
    public void The_marker_receives_the_repository()
    {
        var assembly = Run.Load();
        var marker = assembly.GetType("Fixture.ContactMap", throwOnError: true)!;
        var api = new GeneratedApi(assembly, "Contact");
        var contact = Activator.CreateInstance(api.Model("Contact"))!;

        Assert.Equal(
            ["Column", "DeleteAsync", "DeleteAsync", "GetAsync", "GetAsync", "InsertAsync", "InsertAsync", "Map", "Query",
                "UpdateAsync", "UpdateAsync", "Values"],
            Members(marker, isPublic: true));
        Assert.Equal("contacts", marker.GetField("Table")!.GetRawConstantValue());
        Assert.Same(api.Descriptor, marker.GetField("Descriptor")!.GetValue(null));
        Assert.Equal("full_name", marker.GetMethod("Column")!.Invoke(null, ["Name"]));
        Assert.Equal(api.Values(contact), (object?[])marker.GetMethod("Values")!.Invoke(null, [contact])!);
        Assert.Equal(api.Query(ClosedDataSource.Context()).GetType(),
            marker.GetMethod("Query")!.Invoke(null, [ClosedDataSource.Context()])!.GetType());
    }

    [Fact(DisplayName = "a global-namespace marker of an internal model gets internal members, without the keyed ones when keyless")]
    public void Global_markers_of_internal_keyless_models()
    {
        var run = MappingGenerator.WithGlobal(
            "internal class Note { public string Text { get; set; } = \"\"; }",
            "[ExternalMapping(typeof(Fixture.Note), \"notes\")] [ExternalColumn(nameof(Fixture.Note.Text), \"text\")] public static partial class NoteMap { }");

        var marker = run.Load().GetType("NoteMap", throwOnError: true)!;

        Assert.Empty(Members(marker, isPublic: true));
        Assert.Equal(["Column", "InsertAsync", "InsertAsync", "Map", "Query", "Values"], Members(marker, isPublic: false));
        Assert.True(marker.GetField("Descriptor", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.IsAssembly);
    }

    [Fact(DisplayName = "a key-only model's marker gets get and delete but no update: there is nothing to set")]
    public void Key_only_markers_have_no_update()
    {
        var run = MappingGenerator.Run(
            "public class K { public Guid Id { get; set; } } [ExternalMapping(typeof(K), \"k\")] [ExternalColumn(nameof(K.Id), \"id\", Key = true)] public static partial class KMap { }");

        var marker = run.Load().GetType("Fixture.KMap", throwOnError: true)!;

        Assert.Equal(
            ["Column", "DeleteAsync", "DeleteAsync", "GetAsync", "GetAsync", "InsertAsync", "InsertAsync", "Map", "Query", "Values"],
            Members(marker, isPublic: true));
    }

    private static string[] Members(Type marker, bool isPublic) => marker
        .GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly
            | (isPublic ? System.Reflection.BindingFlags.Public : System.Reflection.BindingFlags.NonPublic))
        .Select(m => m.Name).Order(StringComparer.Ordinal).ToArray();

    [Fact(DisplayName = "two [ExternalColumn]s on one column, compared ignoring case, are ORMLITE053 naming both, and no repository is emitted")]
    public void Shared_columns_are_errors()
    {
        var run = MappingGenerator.Run("""
            public class M { public Guid Id { get; set; } public int First { get; set; } public int Second { get; set; } }
            [ExternalMapping(typeof(M), "m")] [ExternalColumn(nameof(M.Id), "id", Key = true)]
            [ExternalColumn(nameof(M.First), "value")] [ExternalColumn(nameof(M.Second), "VALUE")]
            public static partial class MMap { }
            """);

        var error = run.Single("ORMLITE053");
        Assert.Equal("'M' maps column 'value' more than once (First, Second); give each [ExternalColumn] a column of its own "
            + "(names are compared ignoring case).", error.GetMessage());
        Assert.DoesNotContain("class MOrm", run.Generated);
        Assert.DoesNotContain("partial class MMap", run.Generated);
    }

    [Fact(DisplayName = "a marker named like any member it receives is ORMLITE053, and no repository is emitted")]
    public void Markers_named_like_their_members_are_errors()
    {
        var marker = Run.Load().GetType("Fixture.ContactMap", throwOnError: true)!;
        var received = marker.GetMembers(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(m => m.Name).Distinct().Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["Column", "DeleteAsync", "Descriptor", "GetAsync", "InsertAsync", "Map", "Query", "Table",
            "UpdateAsync", "Values"], received);
        foreach (var name in received)
        {
            var run = MappingGenerator.Run("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] "
                + "[ExternalColumn(nameof(M.Id), \"id\", Key = true)] public static partial class " + name + " { }");

            Assert.Equal("marker class '" + name + "' has the name of a member the generator declares on it, and a member "
                + "cannot be named like its class; rename the marker.", run.Single("ORMLITE053").GetMessage());
            Assert.DoesNotContain("class MOrm", run.Generated);
        }
    }

    [Fact(DisplayName = "an attribute that is not an ORM attribute on a model property leaves the mapping as it is")]
    public void Other_attributes_are_ignored()
    {
        var run = MappingGenerator.Run(
            "public class M { [System.ComponentModel.Description(\"d\")] public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] [ExternalColumn(nameof(M.Id), \"id\", Key = true)] public static partial class MMap { }");

        run.Load();
        Assert.Empty(run.Diagnostics);
    }

    [Fact(DisplayName = "an ORM attribute on a model property names the property and both places")]
    public void Orm_attributes_on_members_name_the_property()
    {
        var run = MappingGenerator.Run(
            "public class M { public Guid Id { get; set; } [NotAColumn] public string N { get; set; } = \"\"; } [ExternalMapping(typeof(M), \"m\")] [ExternalColumn(nameof(M.Id), \"id\", Key = true)] public static partial class MMap { }");

        Assert.Contains("'M.N' carries [NotAColumn], an ORM attribute, at (", run.Single("ORMLITE053").GetMessage());
    }

    [Fact(DisplayName = "the generated Map reads the renamed columns and leaves an unmapped property at its default")]
    public void Map_reads_the_renamed_columns()
    {
        var api = new GeneratedApi(Run.Load(), "Contact");
        var table = new DataTable();
        foreach (var (name, type) in new[] { ("contact_id", typeof(Guid)), ("legacy_id", typeof(Guid)), ("full_name", typeof(string)), ("age", typeof(int)) })
            table.Columns.Add(name, type);
        var id = Guid.NewGuid();
        table.Rows.Add(id, Guid.Empty, "Ann", DBNull.Value);
        using var reader = table.CreateDataReader();
        reader.Read();

        dynamic contact = api.Map(reader);

        Assert.Equal((id, "Ann", (int?)null, ""), ((Guid)contact.ContactId, (string)contact.Name, (int?)contact.Age, (string)contact.Note));
    }

    [Fact(DisplayName = "an unmapped required property stops the build: the generated code could not populate it")]
    public void Unmapped_required_properties_are_errors()
    {
        var run = MappingGenerator.Run("""
            public class M { public Guid Id { get; set; } public required string Name { get; set; } }
            [ExternalMapping(typeof(M), "m")] [ExternalColumn(nameof(M.Id), "id", Key = true)] public static partial class MMap { }
            """);

        Assert.Contains(run.Diagnostics, d => d.Id == "ORMLITE023" && d.GetMessage().Contains("'M.Name'"));
    }

    [Theory(DisplayName = "a mapping the generated code cannot honour is generator error ORMLITE053")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] [ExternalColumn(\"Missing\", \"x\")] public static partial class MMap { }", "names no public property of 'M'")]
    [InlineData("public class M { public Guid Id { get; } } [ExternalMapping(typeof(M), \"m\")] [ExternalColumn(nameof(M.Id), \"id\")] public static partial class MMap { }", "names no public property of 'M'")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] [ExternalColumn(nameof(M.Id), \"a\")] [ExternalColumn(nameof(M.Id), \"b\")] public static partial class MMap { }", "'M.Id' has more than one [ExternalColumn]")]
    [InlineData("public static class Outer { private class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] [ExternalColumn(\"Id\", \"id\")] public static partial class MMap { } }", "is not accessible from this assembly")]
    [InlineData("[ExternalMapping(typeof(int[]), \"m\")] public static partial class MMap { }", "names no model type")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] [ExternalColumn(null!, \"x\")] public static partial class MMap { }", "[ExternalColumn(\"\")] names no public property")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] [ExternalColumn(nameof(M.Id), null!)] public static partial class MMap { }", "needs a table name and a column name")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), null!)] [ExternalColumn(nameof(M.Id), \"id\")] public static partial class MMap { }", "needs a table name and a column name")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] public partial class MMap { }", "'MMap' is not one")]
    [InlineData("public class M { public Guid Id { get; set; } } public static class Outer { [ExternalMapping(typeof(M), \"m\")] public static partial class MMap { } }", "'MMap' is not one")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] public static partial class MMap<T> { }", "'MMap' is not one")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] public static class MMap { }", "'MMap' is not one")]
    public void Unusable_mappings_are_errors(string source, string reason)
    {
        var error = Assert.Single(MappingGenerator.Run(source).Diagnostics,
            d => d.Id == "ORMLITE053" && d.GetMessage().Contains(reason, StringComparison.Ordinal));

        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains(reason, error.GetMessage());
    }

    [Theory(DisplayName = "a model in another assembly is judged from the mapping's assembly, not the model's")]
    [InlineData("public class M { public Guid Id { get; protected internal set; } }", "ORMLITE023", "set accessor")]
    [InlineData("public class M { protected internal M() { } public Guid Id { get; set; } }", "ORMLITE053", "parameterless constructor of 'Library.M' is not accessible")]
    [InlineData("public class M { internal M() { } public Guid Id { get; set; } }", "ORMLITE024", "cannot be built")]
    [InlineData("public class M { public M(int a) { } public Guid Id { get; set; } }", "ORMLITE024", "cannot be built")]
    public void Referenced_models_are_judged_from_the_mapping(string library, string id, string reason)
    {
        var run = MappingGenerator.Run(
            "[ExternalMapping(typeof(Library.M), \"m\")] [ExternalColumn(nameof(Library.M.Id), \"id\", Key = true)] public static partial class MMap { }",
            library);

        Assert.Contains(run.Diagnostics, d => d.Id == id && d.GetMessage().Contains(reason, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a model in another assembly is built by its accessible constructor, which also decides its required members")]
    public void Referenced_models_use_the_accessible_constructor()
    {
        const string marker = "[ExternalMapping(typeof(Library.M), \"m\")] [ExternalColumn(nameof(Library.M.Id), \"id\", Key = true)] public static partial class MMap { }";
        const string hidden = "[System.Diagnostics.CodeAnalysis.SetsRequiredMembers] protected internal M() { } public M(int unused = 0) { }";
        var plain = MappingGenerator.Run(marker, "public class M { " + hidden + " public Guid Id { get; set; } }");
        var required = MappingGenerator.Run(marker, "public class M { " + hidden + " public Guid Id { get; set; } public required string Note { get; set; } }");

        Assert.Empty(plain.Diagnostics);
        Assert.Contains("public static class MOrm", plain.Generated);
        Assert.DoesNotContain(plain.Output.GetDiagnostics(), d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        Assert.Contains("'M.Note' cannot be handled by the generated code: it is required", required.Single("ORMLITE023").GetMessage());
    }

    [Fact(DisplayName = "a static model cannot be mapped externally: it is refused as a static persistence type")]
    public void Static_models_are_refused()
    {
        var run = MappingGenerator.Run(
            "public static class M { public static Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] public static partial class MMap { }");

        Assert.Contains(run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error
            && d.GetMessage().Contains("it is a static class", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a public model in another assembly with public accessors maps without a diagnostic")]
    public void Referenced_public_models_map()
    {
        var run = MappingGenerator.Run(
            "[ExternalMapping(typeof(Library.M), \"m\")] [ExternalColumn(nameof(Library.M.Id), \"id\", Key = true)] public static partial class MMap { }",
            "public class M { public Guid Id { get; set; } }");

        Assert.Empty(run.Diagnostics);
        Assert.Contains("public static class MOrm", run.Generated);
    }

    [Fact(DisplayName = "two mappings of one model are errors that name both locations, and no repository is emitted")]
    public void Two_mappings_are_errors()
    {
        var run = MappingGenerator.Run("""
            public class M { public Guid Id { get; set; } }
            [ExternalMapping(typeof(M), "a")] [ExternalColumn(nameof(M.Id), "id", Key = true)] public static partial class A { }
            [ExternalMapping(typeof(M), "b")] [ExternalColumn(nameof(M.Id), "id", Key = true)] public static partial class B { }
            """);

        var errors = run.Diagnostics.Where(d => d.Id == "ORMLITE053").ToArray();

        Assert.Equal(2, errors.Length);
        Assert.All(errors, e => Assert.Equal(
            "model 'global::Fixture.M' is mapped by more than one [ExternalMapping] ((3,112), (4,112)); keep exactly one.",
            e.GetMessage()));
        Assert.DoesNotContain("class MOrm", run.Generated);
    }

    [Theory(DisplayName = "any class-level ORM attribute on an externally mapped model is ORMLITE053, and no repository is emitted")]
    [InlineData("[Index(nameof(Name), Unique = true)]")]
    [InlineData("[SoftDelete(Tenant = SoftDeleteAttribute.Platform)]")]
    [InlineData("[RelationLoadLimits(MaxDepth = 2)]")]
    public void Class_attributes_on_the_model_are_errors(string attribute)
    {
        var run = MappingGenerator.Run(attribute + """
             public class M { public Guid Id { get; set; } public string Name { get; set; } = ""; public DateTime? DeletedAt { get; set; } }
            [ExternalMapping(typeof(M), "x")] [ExternalColumn(nameof(M.Id), "id", Key = true)] public static partial class MMap { }
            """);

        Assert.Contains("is declared with ORM attributes at", run.Single("ORMLITE053").GetMessage());
        Assert.DoesNotContain("class MOrm", run.Generated);
    }

    [Fact(DisplayName = "a model that is attributed and externally mapped is an error naming both locations")]
    public void Attributed_and_external_is_an_error()
    {
        var run = MappingGenerator.Run("""
            [Table("m")] public class M { public Guid Id { get; set; } }
            [ExternalMapping(typeof(M), "x")] [ExternalColumn(nameof(M.Id), "id", Key = true)] public static partial class MMap { }
            """);

        Assert.Equal(
            "model 'global::Fixture.M' is declared with ORM attributes at (2,27) and mapped by [ExternalMapping] at (3,112); "
            + "map it one way only.",
            run.Single("ORMLITE053").GetMessage());
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(run.Generated, "class MOrm"));
    }

    [Fact(DisplayName = "a file-local model is refused once, ORMLITE025, and the marker gets no member that names it")]
    public void File_local_models_are_refused()
    {
        var run = MappingGenerator.Run("""
            file class M { public Guid Id { get; set; } }
            [ExternalMapping(typeof(M), "file_local_model")] [ExternalColumn(nameof(M.Id), "id", Key = true)]
            public static partial class MMap { }
            """);

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE025", error.Id);
        Assert.Contains("it is a file-local type, which the generated file cannot name", error.GetMessage());
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }
}
