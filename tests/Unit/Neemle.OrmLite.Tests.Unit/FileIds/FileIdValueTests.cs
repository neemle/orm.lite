using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// The value of a file id (ORML-446): the volume, the high and the low half of the file number all take part in equality
// and in the hash, so that two files of one volume whose numbers differ in the high half (the 128-bit identifier of
// Windows) are never one key of a dictionary. Every expectation is written from that definition.
public sealed class FileIdValueTests
{
    [Fact(DisplayName = "ids are equal only when the volume, the high half and the low half are all equal")]
    public void Equality_reads_all_three_parts()
    {
        var id = new FileId(1, 2, 3);

        Assert.True(id.Equals(new FileId(1, 2, 3)));
        Assert.True(id == new FileId(1, 2, 3));
        Assert.True(id.Equals((object)new FileId(1, 2, 3)));
        Assert.False(id.Equals(new FileId(9, 2, 3)));
        Assert.False(id.Equals(new FileId(1, 9, 3)));
        Assert.False(id.Equals(new FileId(1, 2, 9)));
        Assert.True(id != new FileId(1, 9, 3));
        Assert.False(id.Equals((object)"1:2:3"));
    }

    [Fact(DisplayName = "the hash tells ids apart that differ in the high half only")]
    public void The_hash_reads_the_high_half()
    {
        var hashes = Enumerable.Range(1, 32).Select(high => new FileId(1, (ulong)high, 3).GetHashCode()).ToHashSet();

        Assert.True(hashes.Count > 16, "the hash ignores the high half of the file number");
    }

    [Fact(DisplayName = "the hash tells ids apart that differ in the volume only, and in the low half only")]
    public void The_hash_reads_the_volume_and_the_low_half()
    {
        var volumes = Enumerable.Range(1, 32).Select(volume => new FileId((ulong)volume, 2, 3).GetHashCode()).ToHashSet();
        var lows = Enumerable.Range(1, 32).Select(low => new FileId(1, 2, (ulong)low).GetHashCode()).ToHashSet();

        Assert.True(volumes.Count > 16);
        Assert.True(lows.Count > 16);
    }

    [Fact(DisplayName = "two ids that differ in the high half only are two keys of a dictionary")]
    public void The_high_half_separates_dictionary_keys()
    {
        var map = new Dictionary<FileId, string> { [new FileId(1, 1, 3)] = "a", [new FileId(1, 2, 3)] = "b" };

        Assert.Equal(2, map.Count);
        Assert.Equal("b", map[new FileId(1, 2, 3)]);
    }
}
