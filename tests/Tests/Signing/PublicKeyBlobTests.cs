using System.Security.Cryptography;
using System.Xml.Linq;
using Xunit;

namespace Neemle.OrmLite.Tests.Signing;

// ORML-432: the strong-name key the library ships must stay the public half of a pair. build/OrmLite.public.snk is
// read by the compiler as the key of every first-party assembly, and nothing but a reader said it holds no private
// half: a later commit that replaced it with a full pair (sn -k writes 596 bytes for 1024 bits, 1172 for 2048) would
// pass every other gate and publish the private key in the repository and its history. The layout is written in
// PublicKeyBlob from the format, not read from the file, so the file is judged by something it does not define.
public sealed class PublicKeyBlobTests
{
    private static readonly string[] SkippedFolders = ["bin", "obj", ".git"];

    private static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive };

    private static IEnumerable<string> KeyFiles(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.snk", AnyCase)) yield return file;
        foreach (var child in Directory.EnumerateDirectories(folder))
            if (!SkippedFolders.Contains(Path.GetFileName(child), StringComparer.Ordinal))
                foreach (var file in KeyFiles(child)) yield return file;
    }

    private static string Root => RuntimeSources.LibraryRoot();

    private static string Relative(string file) => Path.GetRelativePath(Root, file).Replace('\\', '/');

    private static byte[] Shipped => File.ReadAllBytes(Path.Combine(Root, "build", "OrmLite.public.snk"));

    [Fact(DisplayName = "ORML-432 the key scan finds a key file whatever the case of its extension")]
    public void The_scan_ignores_the_case_of_the_extension()
    {
        var folder = Path.Combine(Path.GetTempPath(), "orml-keyscan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var name in new[] { "Lower.snk", "Upper.SNK", "Mixed.Snk" })
                File.WriteAllBytes(Path.Combine(folder, name), new byte[596]);

            var found = KeyFiles(folder).Select(f => Path.GetFileName(f)!)
                .OrderBy(n => n, StringComparer.Ordinal).ToArray();

            Assert.Equal(["Lower.snk", "Mixed.Snk", "Upper.SNK"], found);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact(DisplayName = "ORML-432 every *.snk of the repository is the 288-byte RSA1 public key blob")]
    public void Every_key_file_is_a_public_blob()
    {
        var files = KeyFiles(Root).ToList();

        Assert.Equal(["build/OrmLite.public.snk"], files.Select(Relative).ToArray());
        var issues = files
            .SelectMany(f => PublicKeyBlob.Issues(File.ReadAllBytes(f)).Select(i => Relative(f) + ": " + i)).ToList();
        Assert.True(issues.Count == 0, string.Join("\n", issues));
    }

    [Fact(DisplayName = "ORML-432 the key file is OrmLitePublicKey of Signing.props and the key of the built Runtime")]
    public void The_key_file_is_the_key_the_build_names_and_carries()
    {
        var props = XDocument.Load(Path.Combine(Root, "build", "Signing.props"));
        var hex = props.Descendants().Single(e => e.Name.LocalName == "OrmLitePublicKey").Value.Trim();

        Assert.Equal(Convert.ToHexString(Shipped), hex, ignoreCase: true);
        var built = typeof(Query<>).Assembly.GetName().GetPublicKey()!;
        Assert.Equal(Convert.ToHexString(Shipped), Convert.ToHexString(built));
    }

    [Fact(DisplayName = "ORML-432 the public key token that docs/development.md gives is the one of the key file")]
    public void The_documented_token_is_the_token_of_the_file()
    {
        var hash = SHA1.HashData(Shipped)[^8..];
        Array.Reverse(hash);

        var token = Convert.ToHexString(hash).ToLowerInvariant();

        Assert.Contains("`" + token + "`", File.ReadAllText(Path.Combine(Root, "docs", "development.md")),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-432 the checker accepts the real key file, a copy and a well-formed synthesized one")]
    public void The_checker_accepts_a_public_blob()
    {
        Assert.Empty(PublicKeyBlob.Issues(Shipped));
        Assert.Empty(PublicKeyBlob.Issues(Shipped.ToArray()));
        Assert.Empty(PublicKeyBlob.Issues(PublicKeyBlob.Synthesized()));
    }

    // A key pair as sn -k writes it: a PRIVATEKEYBLOB (type 0x07, "RSA2") with no strong-name header in front of it.
    private static byte[] Pair(int bits)
    {
        var half = bits / 16;
        var file = new byte[20 + bits / 8 + 5 * half + bits / 8];
        new byte[] { 0x07, 0x02, 0x00, 0x00, 0x00, 0x24, 0x00, 0x00 }.CopyTo(file, 0);
        "RSA2"u8.CopyTo(file.AsSpan(8));
        BitConverter.GetBytes(bits).CopyTo(file, 12);
        new byte[] { 0x01, 0x00, 0x01, 0x00 }.CopyTo(file, 16);
        for (var i = 20; i < file.Length; i++) file[i] = (byte)(i * 5 + 3);
        return file;
    }

    private static byte[] With(Action<byte[]> edit)
    {
        var file = PublicKeyBlob.Synthesized();
        edit(file);
        return file;
    }

    public static TheoryData<string, byte[]> Refused => new()
    {
        { "a 596-byte key pair (1024 bits, RSA2, type 0x07)", Pair(1024) },
        { "a 1172-byte key pair (2048 bits)", Pair(2048) },
        { "a 288-byte blob with the magic RSA2", With(f => "RSA2"u8.CopyTo(f.AsSpan(20))) },
        { "a 288-byte blob of type 0x07", With(f => f[12] = 0x07) },
        { "a truncated blob", PublicKeyBlob.Synthesized()[..287] },
        { "a blob without the 12-byte header", PublicKeyBlob.Synthesized()[12..] },
        { "an empty file", [] },
        { "a header that names another hash", With(f => f[4] = 0x03) },
        { "a bit length of 1024", With(f => f[25] = 0x04) },
        { "another public exponent", With(f => f[28] = 0x03) },
        { "a modulus of zeros", With(f => f.AsSpan(32).Clear()) },
    };

    [Theory(DisplayName = "ORML-432 the checker refuses what is not the public key blob")]
    [MemberData(nameof(Refused))]
    public void The_checker_refuses(string what, byte[] file) =>
        Assert.True(PublicKeyBlob.Issues(file).Count > 0, "the checker accepted " + what);
}
