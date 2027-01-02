using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// Two entities of one simple name get their own class names, and everything that names them follows.
public sealed class EntityNamingTests
{
    private const string Header = "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\n";

    [Fact(DisplayName = "the one-to-one loaders of entities that share a name call the renamed classes")]
    public void One_to_one_loaders_follow_the_renamed_classes()
    {
        var run = Slice.Generate(Slice.Compilation(
        [
            ("Left.cs", Header + """
                namespace Fixture.Left;
                [Table("left_people")] public class Person
                {
                    public System.Guid Id { get; set; }
                    [InverseOneToOne("Person")] public Passport? Passport { get; set; }
                }
                [Table("left_passports")] public class Passport
                {
                    public System.Guid Id { get; set; }
                    public System.Guid PersonId { get; set; }
                    [OneToOne("PersonId", "Passport")]
                    [ForeignKey("fk_left_passport", ReferentialAction.Cascade)]
                    [OneToOneUnique("uq_left_passport")]
                    public Person? Person { get; set; }
                }
                """),
            ("Right.cs", Header + """
                namespace Fixture.Right;
                [Table("right_people")] public class Person { public System.Guid Id { get; set; } }
                [Table("right_passports")] public class Passport { public System.Guid Id { get; set; } }
                """),
        ]));

        Slice.Same([], run.Diagnostics);
        Slice.InOrder(
            [Slice.Flat("Left_PassportOrm.Descriptor"), Slice.Flat("Left_PassportOrm.Map")],
            Bound(run, "Left_PersonOrm", "LoadPassportAsync"));
        Slice.InOrder(
            [Slice.Flat("Left_PersonOrm.Descriptor"), Slice.Flat("Left_PersonOrm.Map")],
            Bound(run, "Left_PassportOrm", "LoadPersonAsync"));
        Assert.True(run.Declares("Right_PersonOrm"));
        Assert.True(run.Declares("Right_PassportOrm"));
    }

    [Fact(DisplayName = "a path that is the start of the other one still tells two entities apart")]
    public void A_nested_entity_of_the_same_name_gets_its_whole_path()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("users")] public class User
            {
                public System.Guid Id { get; set; }
                public class Archive
                {
                    [Table("archived_users")] public class User { public System.Guid Id { get; set; } }
                }
            }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.Same(
            ["UserOrm", "User_Archive_UserOrm"],
            run.ClassNames.Where(n => n.EndsWith("Orm", StringComparison.Ordinal)));
    }

    /// <summary>The members of generated classes the loader binds, each once: how often it reads one is its own
    /// business.</summary>
    private static IEnumerable<string> Bound(Outcome run, string type, string method) => run.Methods(type)
        .Where(m => m.Identifier.Text == method)
        .SelectMany(m => m.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        .Where(a => a.Expression is IdentifierNameSyntax name
            && name.Identifier.Text.EndsWith("Orm", StringComparison.Ordinal))
        .Select(a => Slice.Flat(a))
        .Distinct()
        .Order(StringComparer.Ordinal);
}
