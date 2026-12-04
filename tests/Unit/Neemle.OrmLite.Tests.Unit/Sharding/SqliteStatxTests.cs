using System.Buffers.Binary;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Sharding;

// The pure halves of the real probe: the decoder of the fixed statx layout and the reader of the mount table. Neither
// touches the kernel, so they run on every host; the call itself is exercised against real files in the Integration
// tier.
public sealed class SqliteStatxTests
{
    private static byte[] Buffer(uint mask = 0x17FF)
    {
        var raw = new byte[SqliteStatx.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(raw, mask);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(16), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(28), 0x81A4);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(32), 0x1122334455);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(136), 254);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(140), 7);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(144), 253);
        return raw;
    }

    [Fact(DisplayName = "the decoder reads the type, link count, inode, device and mount id at the fixed offsets")]
    public void Decodes_the_fixed_layout()
    {
        var stat = SqliteStatx.Decode(Buffer());

        Assert.Equal((0x81A4, 3u, 0x1122334455UL, 254u, 7u, 253UL),
            (stat.Mode, stat.Links, stat.Inode, stat.DeviceMajor, stat.DeviceMinor, stat.MountId));
        Assert.True(stat.IsRegular);
        Assert.False(stat.IsDirectory);
    }

    [Theory(DisplayName
        = "a kernel that did not return the type, link count, inode or mount id is refused, never guessed")]
    [InlineData(0x17FFu & ~0x1000u)]
    [InlineData(0x17FFu & ~0x1u)]
    [InlineData(0x17FFu & ~0x4u)]
    [InlineData(0x17FFu & ~0x100u)]
    [InlineData(0u)]
    public void Missing_mask_bits_refuse(uint mask) =>
        Assert.Throws<NotSupportedException>(() => SqliteStatx.Decode(Buffer(mask)));

    [Fact(DisplayName = "a buffer shorter than the fixed layout is refused")]
    public void Short_buffers_refuse() =>
        Assert.Throws<NotSupportedException>(() => SqliteStatx.Decode(new byte[255]));

    [Fact(DisplayName
        = "the mount table gives the type of the mount id, even with optional fields, and nothing for an unknown one")]
    public void Mount_table_is_read()
    {
        string[] lines =
        [
            "22 1 0:21 / /proc rw,nosuid shared:5 - proc proc rw",
            "253 243 254:1 / /scratch rw,relatime shared:9 master:2 - ext4 /dev/vda1 rw,discard",
            "300 243 0:50 / /mnt rw - overlay overlay rw",
            "garbage",
            "301 243 254:1 / /x rw -",
        ];

        Assert.Equal("ext4", SqliteMountTable.TypeOf(lines, 253));
        Assert.Equal("overlay", SqliteMountTable.TypeOf(lines, 300));
        Assert.Equal("proc", SqliteMountTable.TypeOf(lines, 22));
        Assert.Null(SqliteMountTable.TypeOf(lines, 999));
        Assert.Null(SqliteMountTable.TypeOf(lines, 301));
    }

    [Fact(DisplayName
        = "the shipped offsets are the Linux UAPI ones: mask 0, link count 16, mode 28, inode 32, device 136, mount " +
            "id 144")]
    public void Offsets_are_the_uapi_offsets()
    {
        var raw = Buffer();
        raw.AsSpan().Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(raw, 0x1105);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(16), 9);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(28), 0x4000);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(32), 42);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(144), 17);

        var stat = SqliteStatx.Decode(raw);

        Assert.Equal((9u, 42UL, 17UL), (stat.Links, stat.Inode, stat.MountId));
        Assert.True(stat.IsDirectory);
    }
}
