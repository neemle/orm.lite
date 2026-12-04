namespace Neemle.OrmLite.Tests.Unit.Sharding;

// ORML-133 AC-133-01: one pure routing rule, so a key lands in the same slot in every process, runtime and build. The
// golden table below is the observable contract; it is written out by hand, never computed with the function it checks.
public sealed class ShardRoutingTests
{
    [Theory(DisplayName = "the slot of a key is its remainder, never negative, for 2, 3 and 7 slots (golden table)")]
    [InlineData(0L, 2, 0)]
    [InlineData(1L, 2, 1)]
    [InlineData(-1L, 2, 1)]
    [InlineData(-2L, 2, 0)]
    [InlineData(10L, 3, 1)]
    [InlineData(-10L, 3, 2)]
    [InlineData(-7L, 7, 0)]
    [InlineData(-8L, 7, 6)]
    [InlineData(long.MaxValue, 2, 1)]
    [InlineData(long.MaxValue, 3, 1)]
    [InlineData(long.MaxValue, 7, 0)]
    [InlineData(long.MinValue, 2, 0)]
    [InlineData(long.MinValue, 3, 1)]
    [InlineData(long.MinValue, 7, 6)]
    public void Golden_table(long key, int count, int slot) => Assert.Equal(slot, ShardRouting.SlotOf(key, count));

    [Theory(DisplayName = "a layout of fewer than two slots has no routing")]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-3)]
    public void Fewer_than_two_slots_refuse(int count) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ShardRouting.SlotOf(5, count));

    [Fact(DisplayName = "every slot of every count is reached and none is out of range over a sweep of keys")]
    public void Sweep_stays_in_range()
    {
        foreach (var count in new[] { 2, 3, 7 })
        {
            var seen = new HashSet<int>();
            for (var key = -100L; key <= 100L; key++) seen.Add(ShardRouting.SlotOf(key, count));
            Assert.Equal(Enumerable.Range(0, count), seen.OrderBy(s => s));
        }
    }
}
