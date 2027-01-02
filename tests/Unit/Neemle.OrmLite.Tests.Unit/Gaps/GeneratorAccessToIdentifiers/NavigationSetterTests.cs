using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

public sealed class NavigationSetterTests
{
    private const string Source = Slice.Usings + """
        [Table("parents")] public class Parent { public System.Guid Id { get; set; } }
        [Table("children")] public class Child
        {
            public System.Guid Id { get; set; }
            public System.Guid OpenId { get; set; }
            public System.Guid SealedId { get; set; }
            public System.Guid HiddenId { get; set; }
            public System.Guid FrozenId { get; set; }
            public Parent? Open { get; set; }
            public Parent? Sealed { get; private init; }
            public Parent? Hidden { get; private set; }
            public Parent? Frozen { get; init; }
        }
        """;

    private const string NotMapped = "the navigation is not mapped and no loader for it is generated. ";

    [Fact(DisplayName = "a navigation a loader cannot assign is reported by its accessor, and only the public one is loaded")]
    public void A_setter_the_loader_cannot_use_is_named()
    {
        var run = Slice.Generate(Source);

        Slice.Same(
            [
                Refused("Sealed", "its init accessor is private, so a generated loader cannot assign it; " + NotMapped
                    + "Make the accessor public or internal, or mark the property [NotAColumn]"),
                Refused("Hidden", "its set accessor is private, so a generated loader cannot assign it; " + NotMapped
                    + "Make the accessor public or internal, or mark the property [NotAColumn]"),
                Refused("Frozen", "it is init-only, so a generated loader cannot assign it after the entity is built; "
                    + NotMapped + "Give it a public or internal set accessor, or mark the property [NotAColumn]"),
            ],
            run.Diagnostics);
        var connection = Slice.Flat("global::System.Data.Common.DbConnection");
        Slice.InOrder(
            ["LoadOpenAsync"],
            run.Methods("ChildOrm")
                .Where(m => m.Identifier.Text.StartsWith("Load", StringComparison.Ordinal) && Second(m) == connection)
                .Select(m => m.Identifier.Text));
    }

    private static string Second(MethodDeclarationSyntax method) =>
        method.ParameterList.Parameters is [_, var second, _] ? Slice.Flat(second.Type!) : "";

    private static string Refused(string member, string reason) => Slice.Error(
        Slice.At(Source, "Parent? ", member), "ORMLITE023",
        "Property 'Child." + member + "' cannot be handled by the generated code: " + reason);
}
