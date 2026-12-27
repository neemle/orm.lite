using System;
using System.Text.Json;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.JsonbColumns;

public sealed class JsonbValueTests
{
    [Fact]
    public void Parse_keeps_the_exact_text_it_was_given()
    {
        const string document = "{\"b\":1,\"a\":[2,3],\"n\":null}";

        Assert.Equal(document, Jsonb.Parse(document).Json);
        Assert.Equal(document, Jsonb.Parse(document).ToString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("123")]
    [InlineData("\"a string is a JSON document\"")]
    [InlineData("{\"nested\":{\"deep\":[1,2,{\"x\":true}]}}")]
    public void Parse_accepts_every_JSON_document_and_not_only_an_object(string document) =>
        Assert.Equal(document, Jsonb.Parse(document).Json);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("{\"a\":}")]
    [InlineData("{'a':1}")]
    [InlineData("not json at all")]
    [InlineData("{} trailing")]
    public void Parse_REFUSES_text_that_is_not_a_JSON_document(string notJson)
    {
        Assert.ThrowsAny<JsonException>(() => Jsonb.Parse(notJson));
        Assert.False(Jsonb.TryParse(notJson, out var value));
        Assert.Null(value);
    }

    [Fact]
    public void Parse_refuses_null_by_naming_the_argument_rather_than_by_NullReferenceException() =>
        Assert.Throws<ArgumentNullException>(() => Jsonb.Parse(null!));

    [Fact]
    public void TryParse_reports_success_without_throwing()
    {
        Assert.True(Jsonb.TryParse("{\"a\":1}", out var value));
        Assert.NotNull(value);
        Assert.Equal("{\"a\":1}", value!.Json);
    }

    [Fact]
    public void FromStorage_does_NOT_re_parse_because_the_server_already_validated_the_column()
    {
        var fromStorage = Jsonb.FromStorage("this was never valid JSON");

        Assert.Equal("this was never valid JSON", fromStorage.Json);
        Assert.ThrowsAny<JsonException>(() => Jsonb.Parse("this was never valid JSON"));
    }

    [Fact]
    public void Two_documents_with_the_same_text_are_equal_and_hash_alike()
    {
        var left = Jsonb.Parse("{\"a\":1}");
        var right = Jsonb.Parse("{\"a\":1}");

        Assert.Equal(left, right);
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
        Assert.NotEqual(left, Jsonb.Parse("{\"a\":2}"));
        Assert.False(left.Equals(null));
    }

    [Fact]
    public void Equality_is_ORDINAL_text_equality_and_is_NOT_document_equivalence()
    {
        Assert.NotEqual(Jsonb.Parse("{\"a\":1,\"b\":2}"), Jsonb.Parse("{\"b\":2,\"a\":1}"));
        Assert.NotEqual(Jsonb.Parse("{\"a\":1}"), Jsonb.Parse("{ \"a\" : 1 }"));
    }
}
