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
    public void Unusable_mappings_are_errors(string source, string reason)
    {
        var error = MappingGenerator.Run(source).Single("ORMLITE053");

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
}
