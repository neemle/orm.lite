namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>C4: the anchors of the "#" and underlined headings of a page; none for a page that is not read.</summary>
internal static class MarkdownAnchors
{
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

            if (blocks.Read(line) is { } heading && HeadingText.Slug(heading) is { } slug)
            {
                Add(anchors, slug);
            }
        }

        return anchors;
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
