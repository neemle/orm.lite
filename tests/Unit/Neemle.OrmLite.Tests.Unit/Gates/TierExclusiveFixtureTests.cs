// Provenance (ORML-329, FULL, round 1, finding SIZE01): a reviewer-authored test under section 803.8.
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Neemle.OrmLite.Tests.Unit.Maintenance;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates;

public sealed class TierExclusiveFixtureTests
{
    [Fact]
    public void Unit_does_not_compile_the_integration_only_job_fixture() =>
        Assert.Null(typeof(TierExclusiveFixtureTests).Assembly.GetType("Neemle.OrmLite.Tests.FixtureJob", throwOnError: false));

    [Fact]
    public void Integration_does_not_compile_the_unit_only_document_fixture()
    {
        var types = TypeNames(IntegrationAssembly());

        Assert.Contains("Neemle.OrmLite.Tests.FixtureJob", types);
        Assert.DoesNotContain("Neemle.OrmLite.Tests.FixtureDocument", types);
    }

    private static string IntegrationAssembly()
    {
        var unit = Path.Combine(Repository.Root, "tests", "Unit", "Neemle.OrmLite.Tests.Unit");
        var output = Path.GetRelativePath(unit, AppContext.BaseDirectory);
        return Path.Combine(Repository.Root, "tests", "Integration", "Neemle.OrmLite.Tests.Integration", output,
            "Neemle.OrmLite.Tests.Integration.dll");
    }

    private static HashSet<string> TypeNames(string assembly)
    {
        using var image = new PEReader(new MemoryStream(File.ReadAllBytes(assembly)));
        var metadata = image.GetMetadataReader();
        return metadata.TypeDefinitions
            .Select(handle => metadata.GetTypeDefinition(handle))
            .Select(type => metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name))
            .ToHashSet(StringComparer.Ordinal);
    }
}
