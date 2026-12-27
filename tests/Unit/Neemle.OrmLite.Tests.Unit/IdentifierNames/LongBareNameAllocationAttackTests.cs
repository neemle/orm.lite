using System;
using Neemle.OrmLite.Sql;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.IdentifierNames;

public sealed class LongBareNameAllocationAttackTests
{
    private const int Count = 10_000;
    private const string Name = "abcdefghijklmnopqrstuv";

    private static long Measure(bool checkedNames)
    {
        var writer = new SqlWriter(("postgres", 63));
        var before = GC.GetAllocatedBytesForCurrentThread();

        if (checkedNames)
        {
            for (var i = 0; i < Count; i++)
                writer.BareName(Name);
        }
        else
        {
            for (var i = 0; i < Count; i++)
                writer.Bare(Name);
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Fact]
    public void Undelimited_22_character_names_do_not_allocate_per_limit_check()
    {
        Measure(false);
        Measure(true);

        var uncheckedBytes = Measure(false);
        var checkedBytes = Measure(true);

        Assert.True(
            checkedBytes - uncheckedBytes < 8L * Count,
            $"Limit checks allocated {checkedBytes - uncheckedBytes} extra bytes.");
    }
}
