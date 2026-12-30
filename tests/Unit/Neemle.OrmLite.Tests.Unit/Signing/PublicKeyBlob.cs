namespace Neemle.OrmLite.Tests.Unit.Signing;

/// <summary>
/// The layout of a strong-name public key file as the .NET format defines it, written here from the format and never
/// read from the repository's own key (ORML-432): a 12-byte header (SigAlgId 0x2400 for RSA sign, hash algorithm 0x8004
/// for SHA-1, the byte count of the CryptoAPI PUBLICKEYBLOB that follows), then that blob (type 0x06, version 0x02, two
/// reserved bytes, key algorithm 0x2400, the magic "RSA1", the bit length, the 32-bit public exponent, the modulus).
/// A key pair carries the magic "RSA2" and a PRIVATEKEYBLOB (type 0x07) instead, so none of that is in a public file.
/// </summary>
internal static class PublicKeyBlob
{
    internal const int Length = 288;

    private const int ModulusBytes = 256;

    private static readonly byte[] Header = [0x00, 0x24, 0x00, 0x00, 0x04, 0x80, 0x00, 0x00, 0x14, 0x01, 0x00, 0x00];

    private static readonly byte[] BlobHead = [0x06, 0x02, 0x00, 0x00, 0x00, 0x24, 0x00, 0x00];

    private static readonly byte[] Magic = "RSA1"u8.ToArray();

    private static readonly byte[] BitLength = [0x00, 0x08, 0x00, 0x00];

    private static readonly byte[] Exponent = [0x01, 0x00, 0x01, 0x00];

    /// <summary>What is wrong with <paramref name="file"/> as a 2048-bit RSA public key file.</summary>
    internal static List<string> Issues(byte[] file)
    {
        var issues = new List<string>();
        if (file.Length != Length)
        {
            issues.Add("the file is " + file.Length + " bytes, a 2048-bit public key file is " + Length);
            return issues;
        }
        Check(issues, file, 0, Header, "header (SigAlgId, hash algorithm, blob size 276)");
        Check(issues, file, 12, BlobHead, "blob head (type 0x06, version 2, reserved, key algorithm 0x2400)");
        Check(issues, file, 20, Magic, "magic RSA1");
        Check(issues, file, 24, BitLength, "bit length 2048");
        Check(issues, file, 28, Exponent, "public exponent 65537");
        if (file.AsSpan(32, ModulusBytes).IndexOfAnyExcept((byte)0) < 0) issues.Add("the modulus is all zero");
        return issues;
    }

    /// <summary>A well-formed file from the constants above, with a modulus that is not the repository's.</summary>
    internal static byte[] Synthesized()
    {
        var file = new byte[Length];
        Header.CopyTo(file, 0);
        BlobHead.CopyTo(file, 12);
        Magic.CopyTo(file, 20);
        BitLength.CopyTo(file, 24);
        Exponent.CopyTo(file, 28);
        for (var i = 32; i < Length; i++) file[i] = (byte)(i * 7 + 1);
        return file;
    }

    private static void Check(List<string> issues, byte[] file, int offset, byte[] expected, string what)
    {
        if (!file.AsSpan(offset, expected.Length).SequenceEqual(expected))
            issues.Add("bytes " + offset + ".." + (offset + expected.Length - 1) + " are not the " + what);
    }
}
