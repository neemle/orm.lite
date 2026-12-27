using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>C4: the anchors of the "#" and underlined headings of a page, those inside fenced code left out.</summary>
internal static class MarkdownAnchors
{
    private static readonly Regex Opening = new("^ {0,3}(?:(?<fence>`{3,})[^`]*|(?<fence>~{3,}).*)$");

    private static readonly Regex Closing = new("^ {0,3}(?<fence>`{3,}|~{3,})[ \t]*$");

    private static readonly Regex Heading = new("^ {0,3}#{1,6}[ \t]+(?<text>.*?)(?:[ \t]+#+)?[ \t]*$");

    // A target may hold balanced parentheses.
    private static readonly Regex Link = new(
        @"\[(?<text>[^\]]*)\](?:\((?:[^()]|(?<open>\()|(?<-open>\)))*(?(open)(?!))\)|\[[^\]]*\])");

    public static IReadOnlyList<string> Of(string markdown)
    {
        var anchors = new List<string>();
        var fence = "";
        var setext = new SetextHeadings();
        foreach (var line in markdown.Split('\n').Select(line => line.TrimEnd('\r')))
        {
            if (fence.Length > 0)
            {
                var closing = Closing.Match(line).Groups["fence"].Value;
                fence = closing.StartsWith(fence, StringComparison.Ordinal) ? "" : fence;
                continue;
            }

            fence = Opening.Match(line).Groups["fence"].Value;
            var heading = Heading.Match(line);
            if (heading.Success)
            {
                setext.End();
                Add(anchors, Slug(heading.Groups["text"].Value));
            }
            else if (fence.Length > 0)
            {
                setext.End();
            }
            else if (setext.Read(line) is { } underlined)
            {
                Add(anchors, Slug(underlined));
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
