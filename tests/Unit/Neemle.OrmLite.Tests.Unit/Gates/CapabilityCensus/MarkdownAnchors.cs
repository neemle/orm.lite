using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>C4: the anchors of the "#" and underlined headings of a page; none for a page that is not read.</summary>
internal static class MarkdownAnchors
{
    // A target may hold balanced parentheses.
    private static readonly Regex Link = new(
        @"\[(?<text>[^\]]*)\](?:\((?:[^()]|(?<open>\()|(?<-open>\)))*(?(open)(?!))\)|\[[^\]]*\])");

    public static IReadOnlyList<string> Of(string markdown)
    {
        if (MarkdownRefusals.Page(markdown))
        {
            return [];
        }

        var anchors = new List<string>();
        var blocks = new MarkdownBlocks();
        foreach (var line in markdown.Split('\n').Select(line => line.TrimEnd('\r')))
        {
            if (blocks.Refuses(line))
            {
                return [];
            }

            if (blocks.Read(line) is { } heading)
            {
                Add(anchors, Slug(heading));
            }
        }

        return anchors;
    }

    private static string Slug(string heading)
    {
        var text = Link.Replace(heading, "${text}").ToLowerInvariant();
        var kept = text.Where(sign => char.IsLetterOrDigit(sign) || sign is '_' or '-' or ' ');
        return new string(kept.ToArray()).Replace(' ', '-');
    }

    private static void Add(List<string> anchors, string slug)
    {
        var anchor = slug;
        for (var repeat = 1; anchors.Contains(anchor); repeat++)
        {
            anchor = slug + "-" + repeat;
        }

        anchors.Add(anchor);
    }
}
