using System.Reflection;
using System.Runtime.CompilerServices;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Registry;

public sealed class OrmLiteRuntimeVisibilityRosterTests
{
    private static readonly string[] Roster =
    [
        "Neemle.OrmLite.Postgres",
        // ORML-367: the SQL writer reaches the one text-defect detector of the runtime (TextDefects).
        "Neemle.OrmLite.Sql",
        "Neemle.OrmLite.Sqlite",
        "Neemle.OrmLite.Tests",
        // ORML-324: the Unit tier is the one tier that gets InternalsVisibleTo (closed set, Unit Gates/InternalsGrantTests).
        "Neemle.OrmLite.Tests.Unit",
    ];

    [Fact(DisplayName = "the runtime assembly grants InternalsVisibleTo to exactly the Neemle.OrmLite.Postgres, "
        + "Neemle.OrmLite.Sql, Neemle.OrmLite.Sqlite, Neemle.OrmLite.Tests and Neemle.OrmLite.Tests.Unit assemblies, "
        + "each by the key of the library")]
    public void The_runtime_exposes_its_internals_to_exactly_the_two_providers_and_the_library_test_assembly()
    {
        var grants = typeof(Query<>).Assembly
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName)
            .Order()
            .ToArray();

        // ORML-378: a grant by name alone is met by any assembly given that name, so each names the key of the library.
        var key = Convert.ToHexString(typeof(Query<>).Assembly.GetName().GetPublicKey()!);
        Assert.All(grants, g => Assert.EndsWith(", PublicKey=" + key, g, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Roster, grants.Select(g => g[..g.IndexOf(',', StringComparison.Ordinal)]));
    }
}
