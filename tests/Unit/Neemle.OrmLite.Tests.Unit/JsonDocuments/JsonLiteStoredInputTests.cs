namespace Neemle.OrmLite.Tests.Unit.JsonDocuments;

// Section 803 reviewer tests (ORML-309 FULL round 1, T4, Security; T3 is refused SYNTHETIC and not placed). Proposed by the cross-agent reviewer; placed with
// mechanical path fixes only.
public sealed class JsonLiteStoredInputTests
{
    [Fact(DisplayName = "S4 malformed stored text is a System.Text.Json.JsonException from the codec, not a wrapper")]
    public void Malformed_text_is_a_json_exception()
    {
        Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
            _ = global::Neemle.JsonLite.JsonCodec.Read<global::Neemle.JsonLite.JsonLiteValue>("[1,"));
    }
}
