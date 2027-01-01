using System.Reflection;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresUrlPathAllocationTests
{
    [Fact]
    [Trait("Provenance", "ORML-341 FULL R2 SPD-02")]
    public void Path_inspection_does_not_materialize_the_query()
    {
        var method = typeof(PostgresUrl).GetMethod(
            "WrittenPathHoldsAt",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(method);

        var inspect = method!.CreateDelegate<Func<string, bool>>();

        const string prefix = "postgres://h/app?application_name=";
        var ordinary = prefix + new string('x', 8192);
        var separated = prefix + string.Concat(
            Enumerable.Repeat("x?", 4096));

        Assert.Equal(ordinary.Length, separated.Length);

        for (var i = 0; i < 32; i++)
        {
            Assert.False(inspect(ordinary));
            Assert.False(inspect(separated));
        }

        static long Allocated(Func<string, bool> inspect, string url)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();

            for (var i = 0; i < 32; i++)
                if (inspect(url))
                    throw new InvalidOperationException();

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        var ordinaryBytes = Allocated(inspect, ordinary);
        var separatedBytes = Allocated(inspect, separated);

        Assert.True(
            separatedBytes <= ordinaryBytes + 65536,
            $"Ordinary query allocated {ordinaryBytes} bytes, "
            + $"separated query allocated {separatedBytes} bytes.");
    }
}
