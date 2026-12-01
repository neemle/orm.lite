using Neemle.OrmLite.Tests.Unit.Mapping;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.SharedColumns;

/// <summary>ORML-263: two mapped properties of one [Table] or [View] entity that share a column are ORMLITE023.</summary>
public sealed class SharedColumnTests
{
    private const string Id = "ORMLITE023";

    private static string Spelled(Microsoft.CodeAnalysis.Diagnostic d) =>
        d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan);

    [Fact(DisplayName = "AC1 two properties on one column of a table are each an ORMLITE023 at the property, naming the other")]
    public void A_shared_column_of_a_table_is_reported_at_both_properties()
    {
        var run = Generate.Run("""
            [Table("things")] public class Thing
            {
                [Key] public Guid Id { get; set; }
                public string Name { get; set; } = "";
                [Column("name")] public string Other { get; set; } = "";
            }
            """);

        var errors = run.Diagnostics.Where(d => d.Id == Id).ToList();
        Assert.Equal(2, errors.Count);
        Assert.Equal(["Name", "Other"], errors.Select(Spelled).Order(StringComparer.Ordinal));
        var name = errors.Single(d => Spelled(d) == "Name").GetMessage();
        var other = errors.Single(d => Spelled(d) == "Other").GetMessage();
        Assert.Contains("Property 'Thing.Name'", name);
        Assert.Contains("column 'name'", name);
        Assert.Contains("is also the column of 'Other' (", name);
        Assert.Contains("Property 'Thing.Other'", other);
        Assert.Contains("column 'name'", other);
        Assert.Contains("is also the column of 'Name' (", other);
        Assert.DoesNotContain(run.Ids, id => id == "ORMLITE051");
        Assert.Empty(run.CompileErrors);
    }

    [Fact(DisplayName = "AC2 a view follows the same rule, and names that differ only in case share a column")]
    public void A_shared_column_of_a_view_ignores_case()
    {
        var run = Generate.Run("""
            [View("things_v")] public class ThingView
            {
                public Guid Id { get; set; }
                public string Name { get; set; } = "";
                [Column("NAME")] public string Other { get; set; } = "";
            }
            """);

        var errors = run.Diagnostics.Where(d => d.Id == Id).ToList();
        Assert.Equal(["Name", "Other"], errors.Select(Spelled).Order(StringComparer.Ordinal));
        Assert.All(errors, d => Assert.Contains("column 'name'", d.GetMessage(), StringComparison.OrdinalIgnoreCase));
        Assert.All(errors, d => Assert.Contains("ThingView.", d.GetMessage()));
    }

    [Fact(DisplayName = "AC3 three properties on one column are each reported, naming the two others")]
    public void Three_on_one_column_each_name_the_others()
    {
        var run = Generate.Run("""
            [Table("things")] public class Thing
            {
                [Key] public Guid Id { get; set; }
                [Column("x")] public int A { get; set; }
                [Column("x")] public int B { get; set; }
                [Column("X")] public int C { get; set; }
                [Column("y")] public int D { get; set; }
            }
            """);

        var errors = run.Diagnostics.Where(d => d.Id == Id).ToList();
        Assert.Equal(["A", "B", "C"], errors.Select(Spelled).Order(StringComparer.Ordinal));
        var first = errors.Single(d => Spelled(d) == "A").GetMessage();
        Assert.Contains("is also the column of 'B', 'C' (", first);
        Assert.Contains("is also the column of 'A', 'B' (", errors.Single(d => Spelled(d) == "C").GetMessage());
    }

    [Fact(DisplayName = "AC4 distinct columns, and a property left out with [NotAColumn], add no diagnostic")]
    public void Distinct_columns_are_reported_as_before()
    {
        var run = Generate.Run("""
            [Table("things")] public class Thing
            {
                [Key] public Guid Id { get; set; }
                public string Name { get; set; } = "";
                [Column("label")] public string Other { get; set; } = "";
                [NotAColumn] [Column("name")] public string Skipped { get; set; } = "";
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompileErrors);
    }

    [Fact(DisplayName = "AC4 a clash in a single-table family is judged once by the family, with no ORMLITE023")]
    public void A_family_clash_is_left_to_the_family()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R
            {
                public Guid Id { get; set; }
                [Column("x")] public int A { get; set; }
                [Column("x")] public int B { get; set; }
            }
            [Variant("a")] public sealed class V : R { }
            """);

        Assert.DoesNotContain(run.Ids, id => id == Id);
        Assert.Contains("ORMLITE052", run.Ids);
    }

    [Fact(DisplayName = "AC4 a clash in an external mapping is judged once by the mapping, with no ORMLITE023")]
    public void An_external_clash_is_left_to_the_mapping()
    {
        var run = MappingGenerator.Run("""
            public class M { public Guid Id { get; set; } public int First { get; set; } public int Second { get; set; } }

            [ExternalMapping(typeof(M), "ext")]
            [ExternalColumn(nameof(M.Id), "id", Key = true)]
            [ExternalColumn(nameof(M.First), "value")]
            [ExternalColumn(nameof(M.Second), "value")]
            public static partial class MMap { }
            """);

        Assert.DoesNotContain(run.Ids, id => id == Id);
        Assert.Contains("ORMLITE053", run.Ids);
    }

    [Fact(DisplayName = "ORML-262 seam: a plain override of a base member that carries [Column] clashes at the override, once, with no ORMLITE031")]
    public void An_override_inherits_the_base_column_and_clashes_at_the_override()
    {
        var run = Generate.Run("""
            public abstract class Base
            {
                [Column("name")] public virtual string Title { get; set; } = "";
            }
            [Table("things")] public class Thing : Base
            {
                [Key] public Guid Id { get; set; }
                public string Name { get; set; } = "";
                public override string Title { get; set; } = "";
            }
            """);

        var errors = run.Diagnostics.Where(d => d.Id == Id).ToList();
        Assert.Equal(["Name", "Title"], errors.Select(Spelled).Order(StringComparer.Ordinal));
        var title = errors.Single(d => Spelled(d) == "Title");
        var line = title.Location.SourceTree!.GetText().Lines[title.Location.GetLineSpan().StartLinePosition.Line].ToString();
        Assert.Contains("override", line);
        Assert.Contains("column 'name'", title.GetMessage());
        Assert.Contains("is also the column of 'Name' (", title.GetMessage());
        Assert.DoesNotContain(run.Ids, id => id == "ORMLITE031");
        Assert.DoesNotContain(run.Ids, id => id == "ORMLITE051");
    }
}
