using System.Security.Cryptography;
using System.Text;
using Neemle.OrmLite.Tests.Unit.Gates;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class ProbeNullableLoaderBytesTests
{
    [Fact]
    public void Print_the_generated_bytes()
    {
        var generated = GeneratorRun.Generated(
            "[Table(\"targets\")] public class Target { public Guid Id { get; set; } } "
            + "[Table(\"mixed\")] public class Mixed { public Guid Id { get; set; } "
            + "public Guid? FirstId { get; set; } [Reference(\"FirstId\")] public Target? First { get; set; } "
            + "public Guid? SecondId { get; set; } [Reference(\"SecondId\")] public Target? Second { get; set; } "
            + "public Guid ThirdId { get; set; } [Reference(\"ThirdId\")] public Target? Third { get; set; } "
            + "public Guid? FourthId { get; set; } [Reference(\"FourthId\")] public Target? Fourth { get; set; } } "
            + "[Table(\"trailing\")] public class Trailing { public Guid Id { get; set; } "
            + "public Guid? LastId { get; set; } [Reference(\"LastId\")] public Target? Last { get; set; } }");

        Assert.Fail("PROBE624 " + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(generated)))
            + " " + generated.Length);
    }
}
