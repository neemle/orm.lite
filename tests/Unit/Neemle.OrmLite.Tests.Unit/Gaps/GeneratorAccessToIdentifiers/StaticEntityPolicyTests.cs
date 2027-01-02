namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

public sealed class StaticEntityPolicyTests
{
    private const string Source = Slice.Usings + """
        [Table("parents")] public class Parent { public System.Guid Id { get; set; } }
        [Table("registry")] public static class Registry
        {
            [RelationLoad(RelationLoadMode.Explicit)] public static Parent? Current { get; set; }
        }
        [Table("children")] public class Child
        {
            public System.Guid Id { get; set; }
            public System.Guid ParentId { get; set; }
            [RelationLoad(RelationLoadMode.Explicit)] public Parent? Parent { get; set; }
        }
        """;

    [Fact(DisplayName = "a load policy on a static class has no graph binding, while the same policy on a class is accepted")]
    public void A_static_class_has_no_graph_binding()
    {
        var run = Slice.Generate(Source);

        Slice.Same(
            [
                Slice.Error(
                    Slice.At(Source, "static class ", "Registry"), "ORMLITE024",
                    "Entity 'Registry' cannot be built by the generated code: it is a static class, which cannot be a "
                    + "return type, a parameter or a type argument, so static persistence types are not supported and "
                    + "it is not generated. Remove static"),
                Slice.Error(
                    Slice.At(Source, "static Parent? ", "Current"), "ORMLITE037",
                    "Relation policy 'global::Fixture.Registry.Current' is invalid: navigation has no supported graph "
                    + "binding"),
            ],
            run.Diagnostics);
        Assert.False(run.Declares("RegistryOrm"));
        Assert.True(run.Declares("ChildOrm"));
    }
}
