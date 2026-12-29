using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>C4: the lines of a page in order, which give the text of each heading outside fenced code.</summary>
internal sealed class MarkdownBlocks
{
    private static readonly Regex Opening = InventoryRule.Exact("(?<fence>`{3,})[^`]*|(?<fence>~{3,}).*");

    private static readonly Regex Closing = InventoryRule.Exact(" {0,3}(?<fence>`{3,}|~{3,})[ \t]*");

    private static readonly Regex Heading =
        InventoryRule.Exact(" {0,3}#{1,6}[ \t]+(?<text>.*?)(?:[ \t]+#+)?[ \t]*");

    private static readonly Regex ListOrQuote = new(@"^ {0,3}(?:>|(?:[-+*]|\d{1,9}[.)])(?:[ \t]|\z))");

    private readonly SetextHeadings setext = new();

    private string fence = "";

    // A list item or a quote was opened, and no line at column 0 after a blank one has left it.
    private bool contained;

    private bool blank = true;

    // An HTML region lasts to the next blank line.
    private bool html;

    /// <summary>True when this line makes the whole page one that is not read.</summary>
    public bool Refuses(string line) => fence.Length == 0 && MarkdownRefusals.Line(line, html);

    /// <summary>The text of the heading this line completes, null for any other line.</summary>
    public string? Read(string line)
    {
        if (fence.Length > 0)
        {
            Close(line);
            return null;
        }

        if (line.Trim(' ', '\t').Length == 0)
        {
            blank = true;
            html = false;
            setext.End();
            return null;
        }

        if (html)
        {
            return null;
        }

        Contain(line);
        return Block(line);
    }

    private void Close(string line)
    {
        var closing = Closing.Match(line).Groups["fence"].Value;
        fence = closing.StartsWith(fence, StringComparison.Ordinal) ? "" : fence;
    }

    private void Contain(string line)
    {
        if (ListOrQuote.IsMatch(line))
        {
            contained = true;
        }
        else if (blank && line[0] is not (' ' or '\t'))
        {
            contained = false;
        }

        blank = false;
    }

    private string? Block(string line)
    {
        if (line.StartsWith('<'))
        {
            html = true;
            setext.End();
            return null;
        }

        var heading = Heading.Match(line);
        if (heading.Success)
        {
            setext.End();
            contained = contained && line[0] == ' ';
            return heading.Groups["text"].Value;
        }

        fence = Opening.Match(line).Groups["fence"].Value;
        if (fence.Length > 0)
        {
            setext.End();
            return null;
        }

        return setext.Read(line, contained);
    }
}
