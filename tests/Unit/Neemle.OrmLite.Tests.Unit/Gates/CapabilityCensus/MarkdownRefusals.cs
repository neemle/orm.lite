using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>C4: the constructs this reader does not follow. A page that holds one has no anchor at all.</summary>
internal static class MarkdownRefusals
{
    // What may stand before a block inside a list item or a quote, or as an indent.
    private const string Container = @"^(?:[ \t]|>|(?:[-+*]|\d{1,9}[.)])[ \t])*";

    private static readonly Regex LoneReturn = new(@"\r(?!\n)");

    private static readonly Regex FenceMarker = new(Container + "(?:```|~~~)");

    private static readonly Regex HtmlLine = new(Container + "<");

    // A comment, a declaration, an instruction and these four elements do not end at a blank line.
    private static readonly Regex PastBlank = new(
        @"^<(?:(?:pre|script|style|textarea)(?![A-Za-z0-9-])|!|\?)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>P1 a CR that ends no line; P2 front matter.</summary>
    public static bool Page(string markdown) =>
        LoneReturn.IsMatch(markdown) || markdown.Split('\n')[0].TrimEnd() == "---";

    /// <summary>P3 and P4, for a line outside fenced code: a fence in a list item or a quote, an indented one or one
    /// in an HTML region; HTML that is not at column 0, or that a blank line does not end.</summary>
    public static bool Line(string line, bool inHtml) => Fence(line, inHtml) || Html(line);

    private static bool Fence(string line, bool inHtml) =>
        FenceMarker.IsMatch(line)
        && (inHtml
            || !(line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal)));

    private static bool Html(string line) =>
        HtmlLine.IsMatch(line) && (!line.StartsWith('<') || PastBlank.IsMatch(line));
}
