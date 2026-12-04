namespace Neemle.OrmLite;

/// <summary>The one routing rule: slot = key modulo the slot count, normalised to be never negative. It reads nothing
/// but its two arguments, so a key lands in the same slot in every process, runtime and build.</summary>
public static class ShardRouting
{
    public static int SlotOf(long key, int count)
    {
        if (count < 2) throw new ArgumentOutOfRangeException(nameof(count), "a layout has at least two slots.");
        var remainder = key % count;
        return (int)(remainder < 0 ? remainder + count : remainder);
    }
}
