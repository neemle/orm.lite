// Provenance: ORML-333, FULL pass, round 1 (SPD-01): Inspection_only_models_do_not_accumulate_soft_registrations.
using System.Collections.Concurrent;
using System.Reflection;
using Neemle.OrmLite;
using Xunit;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests.Unit.LiveOnlyIndex;

[Collection("GraphRegistry")]
public sealed class GeneratedModelRetentionTests
{
    [Fact]
    public void Inspection_only_models_do_not_accumulate_soft_registrations()
    {
        const string source = """
            [Table("fixture_retention_probe")]
            [SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
            public class RetentionProbe
            {
                [Key]
                public Guid Id { get; set; }
                public DateTime? DeletedAt { get; set; }
            }
            """;

        static int Registrations() =>
            OrmMeta.SoftEntries().Count(
                entry => entry.Table == "fixture_retention_probe");

        var before = Registrations();

        for (var i = 0; i < 4; i++)
        {
            var (diagnostics, _, output) = Run(source);
            Assert.Empty(diagnostics);

            var model = GeneratedModel.Of(output, unlisted: true);
            Assert.NotNull(model.Soft("RetentionProbe"));
        }

        Assert.Equal(before, Registrations());
    }

    // The fixture's own module initializer stands for a registration that lands while the model is being loaded.
    [Fact]
    public void Loading_an_unlisted_model_keeps_the_migration_sources_registered_beside_it()
    {
        const string neighbour = "RetentionNeighbour";
        const string source = """
            [Table("fixture_neighbour_sibling")]
            public class NeighbourSibling
            {
                [Key]
                public Guid Id { get; set; }
            }

            internal static class Neighbour
            {
                [System.Runtime.CompilerServices.ModuleInitializer]
                internal static void Register() =>
                    OrmMigrationRegistry.Register("RetentionNeighbour", () => System.Array.Empty<MigrationContribution>());
            }
            """;

        var sources = (ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>>)
            typeof(OrmMigrationRegistry).GetField("Sources", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        try
        {
            var (diagnostics, _, output) = Run(source);
            Assert.Empty(diagnostics);

            var model = GeneratedModel.Of(output, unlisted: true);
            model.RunModuleInitializer();

            Assert.True(model.Has("OrmMigrationsInit"));
            Assert.Contains(neighbour, OrmMigrationRegistry.Tokens);
            Assert.DoesNotContain(model.Token, OrmMigrationRegistry.Tokens);
        }
        finally
        {
            sources.TryRemove(neighbour, out _);
        }
    }

    // Provenance: ORML-333, FULL pass, round 2 (SUP-02).
    [Fact]
    public void Fixture_owned_initializer_survives_a_generated_class_namesake()
    {
        const string source = """
            [Table("fixture_namesake_probe")]
            public class Probe
            {
                [Key] public Guid Id { get; set; }
            }

            internal static class OrmMetaInit
            {
                public static bool Ran;

                [System.Runtime.CompilerServices.ModuleInitializer]
                internal static void Start() => Ran = true;
            }
            """;

        var (diagnostics, _, output) = Run(source);
        Assert.Empty(diagnostics);

        var model = GeneratedModel.Of(output, unlisted: true);
        model.RunModuleInitializer();

        var fixture = model.Class("ProbeOrm").Assembly
            .GetType("Fixture.OrmMetaInit", throwOnError: true)!;

        Assert.True((bool)fixture.GetField("Ran")!.GetValue(null)!);
    }
}
