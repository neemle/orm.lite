namespace Neemle.OrmLite.Tests.Unit.Diagnostics;

// ORML-385: a parameter named as a secret label has its value redacted whatever the value looks like.
public sealed class ParameterNameRedactionTests
{
    [Theory]
    [InlineData("password")]
    [InlineData("@password")]
    [InlineData(":api_key")]
    [InlineData("$Token")]
    [InlineData("?pin")]
    [InlineData("user_password")]
    [InlineData("Authorization")]
    public void A_secret_name_redacts_a_short_value(string name) =>
        Assert.Equal(ParameterRedactor.Redacted, ParameterRedactor.Describe(name, "rosebud", 64));

    // ORML-385 (TL): an exact label word ends a camelCase name too, whatever the case of the word.
    [Theory]
    [InlineData("userPin")]
    [InlineData("newOtp")]
    [InlineData("dbPass")]
    [InlineData("accessJwt")]
    [InlineData("userPIN")]
    [InlineData("key2Pin")]
    [InlineData("user_pAss")]
    [InlineData("DBPass")]
    [InlineData("SMSOtp")]
    [InlineData("HTTPAuth")]
    [InlineData("XMLPin")]
    [InlineData("SQLJwt")]
    [InlineData("IDPin")]
    public void A_camel_case_name_ending_in_a_label_word_redacts_its_value(string name) =>
        Assert.Equal(ParameterRedactor.Redacted, ParameterRedactor.Describe(name, "rosebud", 64));

    [Theory]
    [InlineData("bypass")]
    [InlineData("compass")]
    [InlineData("spinner")]
    [InlineData("Pinned")]
    [InlineData("OTPCode")]
    [InlineData("PinCode")]
    [InlineData("USERPIN")]
    public void A_name_that_only_contains_an_exact_label_word_keeps_its_value(string name) =>
        Assert.Equal("rosebud", ParameterRedactor.Describe(name, "rosebud", 64));

    [Fact]
    public void A_secret_name_redacts_a_non_text_value() =>
        Assert.Equal(ParameterRedactor.Redacted, ParameterRedactor.Describe("pin", 1234, 64));

    [Fact]
    public void A_very_long_name_is_treated_as_secret() =>
        Assert.Equal(ParameterRedactor.Redacted, ParameterRedactor.Describe(new string('a', 300), "x", 64));

    [Theory]
    [InlineData("name")]
    [InlineData("@p0")]
    [InlineData("pinned")]
    [InlineData("@")]
    [InlineData("")]
    [InlineData(null)]
    public void Any_other_name_leaves_the_value_to_its_own_shape(string? name) =>
        Assert.Equal("rosebud", ParameterRedactor.Describe(name, "rosebud", 64));

    [Theory]
    [InlineData("password")]
    [InlineData("name")]
    [InlineData(null)]
    public void A_null_value_stays_null(string? name)
    {
        Assert.Null(ParameterRedactor.Describe(name, null, 64));
        Assert.Null(ParameterRedactor.Describe(name, DBNull.Value, 64));
    }

    [Fact]
    public void A_secret_shaped_value_is_still_redacted_under_a_plain_name() =>
        Assert.Equal(
            ParameterRedactor.Redacted,
            ParameterRedactor.Describe("control", "Bearer abcdefghijklmnopqrstuvwxyz0123456789", 64));
}
