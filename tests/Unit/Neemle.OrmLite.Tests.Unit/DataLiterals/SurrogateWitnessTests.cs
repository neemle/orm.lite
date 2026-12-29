// Provenance: ORML-335, section 803 FULL pass, round 1.
using System;
using System.IO;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.DataLiterals;

public sealed class SurrogateWitnessTests
{
    [Fact]
    public void Discovery_regression_has_a_unit_witness()
    {
        var path = Path.Combine(RuntimeSources.LibraryRoot(),
            "tests", "unit-witness.txt");
        var prefix = typeof(SurrogateDiscoveryTests).FullName + "\t";

        Assert.Contains(File.ReadLines(path),
            line => line.StartsWith(prefix, StringComparison.Ordinal));
    }
}
