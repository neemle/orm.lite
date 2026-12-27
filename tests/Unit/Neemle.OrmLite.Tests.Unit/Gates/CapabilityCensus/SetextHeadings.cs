using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>C4: the paragraph an "=" or "-" line turns into a heading. Text of a list item, a quote or an HTML
/// block is no such paragraph; it lasts to the next blank line, "#" heading or fence.</summary>
internal sealed class SetextHeadings
{
    private static readonly Regex Underline = new("^ {0,3}(?:=+|-+)[ \t]*$");

    private static readonly Regex Break = new("^ {0,3}([-*_])[ \t]*(?:\\1[ \t]*){2,}$");

    private static readonly Regex Indented = new("^(?: {4}| {0,3}\t)");

    private static readonly Regex Block = new(@"^ {0,3}(?:>|<|(?:[-+*]|\d{1,9}[.)])(?:[ \t]|$))");

    private static readonly Regex Interrupting = new(@"^ {0,3}(?:>|(?:[-+*]|1[.)])[ \t]+\S)");

    private readonly List<string> paragraph = [];

    private bool opaque;

    public void End()
    {
        paragraph.Clear();
        opaque = false;
    }

    /// <summary>The text of the heading this line underlines, null for any other line.</summary>
    public string? Read(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            End();
            return null;
        }

        if (opaque)
        {
            return null;
        }

        if (paragraph.Count > 0 && Underline.IsMatch(line))
        {
            var heading = string.Join('\n', paragraph);
            End();
            return heading;
        }

        Continue(line);
        return null;
    }

    private void Continue(string line)
    {
        if (Break.IsMatch(line))
        {
            End();
        }
        else if ((paragraph.Count == 0 ? Block : Interrupting).IsMatch(line))
        {
            End();
            opaque = true;
        }
        else if (paragraph.Count > 0 || !Indented.IsMatch(line))
        {
            paragraph.Add(line.Trim());
        }
    }
}
