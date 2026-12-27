// ORML-333, Architecture Decision e2290b2d (I5, I6): the isolation contract of GeneratedModel's unlisted load.
using System.Collections;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.LiveOnlyIndex;

[Collection("GraphRegistry")]
public sealed class GeneratedModelContractTests
{
    [Fact(DisplayName = "running the initializer of an unlisted model without the generated entity class throws")]
    public void A_missing_generated_entity_class_fails_the_run()
    {
        // Compiled without the generator, so the assembly holds no Neemle.OrmLite.Generated.OrmMetaInit.
        var output = CSharpCompilation.Create(
            "UngeneratedFixture",
            [CSharpSyntaxTree.ParseText("namespace Fixture; public sealed class Bare { }")],
            GeneratorReferences.All,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = GeneratedModel.Of(output, unlisted: true);

        var failure = Assert.Throws<TypeLoadException>(() => model.RunModuleInitializer());

        Assert.Contains("Neemle.OrmLite.Generated.OrmMetaInit", failure.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the unlisted-load regressions leave the key set of the entity registry unchanged")]
    public void Unlisted_load_regressions_register_no_entity()
    {
        var before = RegisteredTypes();

        var regressions = new GeneratedModelRetentionTests();
        regressions.Inspection_only_models_do_not_accumulate_soft_registrations();
        regressions.Loading_an_unlisted_model_keeps_the_migration_sources_registered_beside_it();

        var after = RegisteredTypes();
        Assert.Empty(after.Except(before).Select(t => t.FullName));
        Assert.Empty(before.Except(after).Select(t => t.FullName));
    }

    private static HashSet<Type> RegisteredTypes()
    {
        var map = (IDictionary)typeof(OrmMeta)
            .GetField("Map", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetValue(null)!;
        return map.Keys.Cast<Type>().ToHashSet();
    }
}
