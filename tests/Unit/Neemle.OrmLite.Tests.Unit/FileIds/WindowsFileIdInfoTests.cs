using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// The decoder of the Windows reply (ORML-446, AC7). Every buffer is written by hand from the FILE_ID_INFO page of
// Microsoft Learn (winbase.h): a ULONGLONG VolumeSerialNumber at 0 and a FILE_ID_128 FileId of sixteen bytes at 8, 24
// bytes in all, little-endian. A byte pattern 0x10, 0x11, ... makes each half asymmetric: the first eight identifier
// bytes read as one little-endian number are 0x1716151413121110 and the last eight 0x1F1E1D1C1B1A1918. None of this ran
// on Windows.
public sealed class WindowsFileIdInfoTests
{
    private static byte[] Reply(ulong volume = 0x0807060504030201, byte[]? identifier = null)
    {
        var raw = new byte[24];
        for (var i = 0; i < 8; i++) raw[i] = (byte)(volume >> (8 * i));
        var bytes = identifier ?? Enumerable.Range(0x10, 16).Select(i => (byte)i).ToArray();
        bytes.CopyTo(raw, 8);
        return raw;
    }

    [Fact(DisplayName = "a 24-byte reply gives the volume, the first eight identifier bytes as the low half and the " +
        "last eight as the high half")]
    public void A_valid_reply_is_split_as_documented() =>
        Assert.Equal(new FileId(0x0807060504030201, 0x1F1E1D1C1B1A1918, 0x1716151413121110),
            WindowsFileIdInfo.Decode(Reply()));

    [Theory(DisplayName = "a buffer of any other length gives no id")]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(23)]
    [InlineData(25)]
    [InlineData(32)]
    public void Another_length_gives_none(int length) =>
        Assert.Null(WindowsFileIdInfo.Decode(Enumerable.Repeat((byte)0x11, length).ToArray()));

    [Fact(DisplayName = "an identifier of sixteen zero bytes is no id, whatever the volume")]
    public void A_zero_identifier_gives_none() =>
        Assert.Null(WindowsFileIdInfo.Decode(Reply(identifier: new byte[16])));

    [Fact(DisplayName = "an identifier whose low half alone is non-zero, or whose high half alone is, is an id")]
    public void One_non_zero_half_is_an_id()
    {
        var low = new byte[16];
        low[0] = 7;
        var high = new byte[16];
        high[15] = 9;

        Assert.Equal(new FileId(0x0807060504030201, 0, 7), WindowsFileIdInfo.Decode(Reply(identifier: low)));
        Assert.Equal(new FileId(0x0807060504030201, 0x0900000000000000, 0), WindowsFileIdInfo.Decode(Reply(identifier: high)));
    }

    [Fact(DisplayName = "the volume serial number is part of the id: one identifier on two volumes is two files")]
    public void The_volume_is_part_of_the_id() =>
        Assert.NotEqual(WindowsFileIdInfo.Decode(Reply(volume: 1)), WindowsFileIdInfo.Decode(Reply(volume: 2)));

    [Fact(DisplayName = "a volume serial number of zero does not make the reply none")]
    public void A_zero_volume_is_not_none() =>
        Assert.NotNull(WindowsFileIdInfo.Decode(Reply(volume: 0)));

    [Fact(DisplayName = "the two halves of the identifier are not interchangeable")]
    public void The_halves_keep_their_place()
    {
        var identifier = Enumerable.Range(0x10, 16).Select(i => (byte)i).ToArray();
        var reversed = identifier[8..].Concat(identifier[..8]).ToArray();

        Assert.NotEqual(WindowsFileIdInfo.Decode(Reply()), WindowsFileIdInfo.Decode(Reply(identifier: reversed)));
    }
}
