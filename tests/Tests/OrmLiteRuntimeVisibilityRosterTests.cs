using System.Reflection;
using System.Runtime.CompilerServices;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests;

public sealed class OrmLiteRuntimeVisibilityRosterTests
{
    private static readonly string[] Roster =
    [
        "Neemle.OrmLite.Postgres",
        "Neemle.OrmLite.Sqlite",
        "Neemle.OrmLite.Tests",
    ];

    [Fact(DisplayName = "the runtime assembly grants InternalsVisibleTo to exactly the Neemle.OrmLite.Postgres, Neemle.OrmLite.Sqlite and Neemle.OrmLite.Tests assemblies")]
    public void The_runtime_exposes_its_internals_to_exactly_the_provider_assemblies_and_the_library_test_assembly()
    {
        var granted = typeof(Query<>).Assembly
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName)
            .Order()
            .ToArray();

        Assert.Equal(Roster, granted);
    }
}
