using System.Buffers.Binary;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// The narrow decode of the file-id read (ORML-446, AC3). Every buffer here is built by hand from the statx(2) manual
// page, never from the decoder: stx_mask u32 at 0, stx_nlink at 16, stx_mode u16 at 28, stx_ino u64 at 32,
// stx_rdev_major and minor at 128 and 132, stx_dev_major and minor at 136 and 140, stx_mnt_id u64 at 144. STATX_TYPE
// is 0x1 and STATX_INO is 0x100 (linux/stat.h). The id is the device (major in the high half of the volume, minor in
// the low half) and the inode (the low half of the file number).
public sealed class LinuxFileIdDecodeTests
{
    private const uint TypeBit = 0x1;

    private const uint InodeBit = 0x100;

    private const ushort RegularMode = 0x81A4;

    private static byte[] Buffer(uint mask = TypeBit | InodeBit, ushort mode = RegularMode, ulong inode = 0x1122334455,
        uint major = 254, uint minor = 7)
    {
        var raw = new byte[SqliteStatx.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(raw, mask);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(28), mode);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(32), inode);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(128), 91);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(132), 92);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(136), major);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(140), minor);
        return raw;
    }

    [Fact(DisplayName = "a buffer whose mask lacks the mount id and the link count still gives the device and inode")]
    public void No_mount_id_is_needed()
    {
        var id = SqliteStatx.DecodeId(Buffer(TypeBit | InodeBit));

        Assert.Equal(new FileId((254UL << 32) | 7, 0, 0x1122334455), id);
    }

    [Fact(DisplayName = "the device is the device of the file (136 and 140), not the device it stands for (128, 132)")]
    public void The_device_is_read_at_136_and_140() =>
        Assert.Equal((254UL << 32) | 7, SqliteStatx.DecodeId(Buffer())!.Value.Volume);

    [Fact(DisplayName = "major and minor are not interchangeable: 254:7 and 7:254 are two devices")]
    public void Major_and_minor_keep_their_place()
    {
        var one = SqliteStatx.DecodeId(Buffer(major: 254, minor: 7));
        var other = SqliteStatx.DecodeId(Buffer(major: 7, minor: 254));

        Assert.NotEqual(one, other);
        Assert.Equal((7UL << 32) | 254, other!.Value.Volume);
    }

    [Fact(DisplayName = "the inode keeps all 64 bits")]
    public void The_inode_is_not_truncated() =>
        Assert.Equal(0xFFFF_FFFF_FFFF_FFFEUL, SqliteStatx.DecodeId(Buffer(inode: 0xFFFF_FFFF_FFFF_FFFE))!.Value.Low);

    [Theory(DisplayName = "a mask without the type or without the inode gives no id")]
    [InlineData(InodeBit)]
    [InlineData(TypeBit)]
    [InlineData(0u)]
    [InlineData(0x7FFu & ~TypeBit)]
    [InlineData(0x17FFu & ~InodeBit)]
    public void A_masked_field_gives_none(uint mask) => Assert.Null(SqliteStatx.DecodeId(Buffer(mask)));

    [Fact(DisplayName = "a buffer shorter than the fixed layout gives no id and does not throw")]
    public void A_short_buffer_gives_none() => Assert.Null(SqliteStatx.DecodeId(new byte[255]));

    [Fact(DisplayName = "an inode of zero is no id")]
    public void A_zero_inode_gives_none() => Assert.Null(SqliteStatx.DecodeId(Buffer(inode: 0)));

    [Theory(DisplayName = "only a regular file has an id: a directory, link, device, socket and pipe have none")]
    [InlineData((ushort)0x41ED)]
    [InlineData((ushort)0xA1FF)]
    [InlineData((ushort)0x61B0)]
    [InlineData((ushort)0x21B0)]
    [InlineData((ushort)0xC1FF)]
    [InlineData((ushort)0x11B4)]
    public void A_non_regular_entry_gives_none(ushort mode) => Assert.Null(SqliteStatx.DecodeId(Buffer(mode: mode)));

    [Fact(DisplayName = "the strict decode of the sharding admission is unchanged: it still refuses a mask without " +
        "the mount id")]
    public void The_strict_decode_still_needs_the_mount_id() =>
        Assert.Throws<NotSupportedException>(() => SqliteStatx.Decode(Buffer(TypeBit | InodeBit)));
}
