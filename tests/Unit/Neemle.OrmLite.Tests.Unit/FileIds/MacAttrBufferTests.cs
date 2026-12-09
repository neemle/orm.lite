using System.Buffers.Binary;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// The decoder of the macOS getattrlist reply (ORML-446, AC7). Every buffer is written by hand from the getattrlist(2)
// manual page and sys/attr.h: a u_int32_t length that includes itself at 0; the returned-attributes set (an
// attribute_set_t of five u_int32_t, the common group first) at 4; then the fsid_t (two int32_t) at 24 and the file id
// (u_int64_t) at 32, 40 bytes in all. The constants are the header's: ATTR_CMN_FSID 0x00000004, ATTR_CMN_FILEID
// 0x02000000, ATTR_CMN_RETURNED_ATTRS 0x80000000. The CI runs these rows only; a manual run of
// the real call on macOS (APFS, not a CI result) agreed with this layout.
public sealed class MacAttrBufferTests
{
    private const uint Fsid = 0x00000004;

    private const uint FileId = 0x02000000;

    private const uint Returned = 0x80000000;

    private static byte[] Reply(uint returned = Returned | Fsid | FileId, uint length = 40, int fsid0 = 0x11223344,
        int fsid1 = 0x55667788, ulong file = 0x0102030405060708)
    {
        var raw = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(raw, length);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4), returned);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(24), fsid0);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(28), fsid1);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(32), file);
        return raw;
    }

    [Fact(DisplayName = "a reply that returned the fsid and the file id gives the two fsid halves as the volume and " +
        "the file id as the low half")]
    public void A_valid_reply_gives_an_id()
    {
        var reply = MacAttrBuffer.Decode(Reply(), out var id);

        Assert.Equal(MacAttrReply.Id, reply);
        Assert.Equal(new Neemle.OrmLite.Sqlite.FileId(0x1122334455667788, 0, 0x0102030405060708), id);
    }

    [Fact(DisplayName = "a negative fsid half is read as 32 bits, not sign-extended")]
    public void A_negative_fsid_half_is_not_sign_extended()
    {
        MacAttrBuffer.Decode(Reply(fsid0: 0x7FFFFFFF, fsid1: unchecked((int)0x80000001)), out var id);

        Assert.Equal(0x7FFFFFFF80000001UL, id.Volume);
    }

    [Fact(DisplayName = "the fsid halves are not interchangeable")]
    public void The_fsid_halves_keep_their_place()
    {
        MacAttrBuffer.Decode(Reply(fsid0: 1, fsid1: 2), out var one);
        MacAttrBuffer.Decode(Reply(fsid0: 2, fsid1: 1), out var other);

        Assert.NotEqual(one, other);
    }

    [Fact(DisplayName = "a set without the fsid is no id for this path, and one without the file id is none too")]
    public void A_missing_attribute_is_a_per_path_none()
    {
        Assert.Equal(MacAttrReply.NoId, MacAttrBuffer.Decode(Reply(returned: Returned | FileId, length: 32), out _));
        Assert.Equal(MacAttrReply.NoId, MacAttrBuffer.Decode(Reply(returned: Returned | Fsid, length: 32), out _));
        Assert.Equal(MacAttrReply.NoId, MacAttrBuffer.Decode(Reply(returned: Returned, length: 24), out _));
    }

    [Fact(DisplayName = "a set that lacks an attribute is a per-path none even when the length field is the expected one")]
    public void A_missing_attribute_wins_over_the_length() =>
        Assert.Equal(MacAttrReply.NoId, MacAttrBuffer.Decode(Reply(returned: Returned | Fsid), out _));

    [Theory(DisplayName = "a length field other than 40 on a complete set means a layout the decoder does not know")]
    [InlineData(0u)]
    [InlineData(32u)]
    [InlineData(39u)]
    [InlineData(41u)]
    [InlineData(48u)]
    public void Another_length_is_unexpected(uint length) =>
        Assert.Equal(MacAttrReply.Unexpected, MacAttrBuffer.Decode(Reply(length: length), out _));

    [Fact(DisplayName = "a buffer shorter than 40 bytes is unexpected")]
    public void A_short_buffer_is_unexpected() =>
        Assert.Equal(MacAttrReply.Unexpected, MacAttrBuffer.Decode(new byte[39], out _));

    [Fact(DisplayName = "a file id of zero is no id")]
    public void A_zero_file_id_is_none() =>
        Assert.Equal(MacAttrReply.NoId, MacAttrBuffer.Decode(Reply(file: 0), out _));

    [Fact(DisplayName = "an fsid of zero does not make the reply none")]
    public void A_zero_fsid_is_not_none() =>
        Assert.Equal(MacAttrReply.Id, MacAttrBuffer.Decode(Reply(fsid0: 0, fsid1: 0), out _));
}
