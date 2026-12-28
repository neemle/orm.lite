using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>C4: the constructs this reader does not follow. A page that holds one has no anchor at all.</summary>
internal static class MarkdownRefusals
{
    // What may stand before a block inside a list item or a quote, or as an indent.
    private const string Container = @"^(?:[ \t]|>|(?:[-+*]|\d{1,9}[.)])[ \t])*";

    private static readonly Regex LoneReturn = new(@"\r(?!\n)");

    private static readonly Regex FenceMarker = new(Container + "(?:```|~~~)");

    /// <summary>P1 a CR that ends no line; P2 front matter.</summary>
    public static bool Page(string markdown) =>
        LoneReturn.IsMatch(markdown) || markdown.Split('\n')[0].TrimEnd() == "---";

    /// <summary>P3, for a line outside fenced code: a fence in a list item or a quote, or an indented one.</summary>
    public static bool Line(string line) =>
        FenceMarker.IsMatch(line)
        && !line.StartsWith("```", StringComparison.Ordinal)
        && !line.StartsWith("~~~", StringComparison.Ordinal);
}
