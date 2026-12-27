using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class MarkdownAnchorsTests
{
    [Theory(DisplayName = "C4: an anchor is the slug of a heading")]
    [InlineData("# Lock rows in a unit of work", "lock-rows-in-a-unit-of-work")]
    [InlineData("## 6. Try `GraphPath<T>`, then_stop - now ##", "6-try-graphpatht-then_stop---now")]
    [InlineData("### See [the guide](docs/a.md#b) and [this][1]", "see-the-guide-and-this")]
    public void A_heading_gives_its_slug(string heading, string anchor) =>
        Assert.Equal([anchor], MarkdownAnchors.Of(heading));

    [Theory(DisplayName = "C4: a paragraph underlined with = or - is a heading")]
    [InlineData("Title\n---\n", "title")]
    [InlineData("text\n\n  Title\n=\n", "title")]
    [InlineData("## A\nTitle\n===\n", "a", "title")]
    public void An_underlined_paragraph_gives_its_slug(string page, params string[] anchors) =>
        Assert.Equal(anchors, MarkdownAnchors.Of(page));

    [Fact(DisplayName = "C4: a repeated heading is numbered from one")]
    public void Repeats_are_numbered() =>
        Assert.Equal(["a", "a-1", "a-2"], MarkdownAnchors.Of("# A\r\n## A\r\n## A\r\n"));

    [Theory(DisplayName = "C4: a line inside fenced code, or one that is no heading, gives no anchor")]
    [InlineData("```sh\n# inside\n```\n")]
    [InlineData("~~~~\n~~~\n# inside\n~~~~\n")]
    [InlineData("````\n```\n# inside\n````\n")]
    [InlineData("```\n```sh\n# inside\n```\n")]
    [InlineData("#inside\n    # inside\ninside\n")]
    [InlineData("\n---\n===\n\n")]
    [InlineData("- item\ntext\n---\n")]
    [InlineData("text\n- item\n---\n")]
    [InlineData("> quote\n===\n\n")]
    [InlineData("<div>\ntext\n===\n\n")]
    [InlineData("    code\n---\n")]
    [InlineData("text\n***\n---\n")]
    [InlineData("text\n```\n```\n---\n")]
    public void Fenced_and_plain_lines_give_none(string text) =>
        Assert.Equal(["after"], MarkdownAnchors.Of(text + "# After\n"));
}
