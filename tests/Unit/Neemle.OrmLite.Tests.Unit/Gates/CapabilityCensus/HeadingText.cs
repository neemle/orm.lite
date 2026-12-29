using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>C4: the slug of a heading text, none for text of which it is not known what a page renders.</summary>
internal static class HeadingText
{
    private const string Code = "(?<!`)`[^`]+`(?!`)";

    // A label holds no link: one level of brackets that neither "(" nor "[" follows.
    private const string Label = @"(?:" + Code + @"|[^\[\]`]|\[(?:" + Code + @"|[^\[\]`])*\](?![(\[]))*";

    // A target holds no white space, and balanced parentheses to two inner levels.
    private const string Target = @"\((?:[^()\s]|\((?:[^()\s]|\([^()\s]*\))*\))*\)";

    private static readonly Regex CodeSpan = new(Code);

    // Code spans are consumed first, so brackets inside code are literal.
    private static readonly Regex CodeOrLink = new(
        "(?<code>" + Code + @")|\[(?<label>" + Label + @")\](?:" + Target + @"|\[[^\[\]]*\])");

    private static readonly Regex Markup = new(@"[<\\]|!\[|&#?[A-Za-z0-9]+;");

    private static readonly Regex Unread = new(@"`|\]\(|(?<![\p{L}\p{Nd}])_|_(?![\p{L}\p{Nd}])");

    public static string? Slug(string heading)
    {
        var plain = CodeSpan.Replace(heading, "x");
        if (heading.EnumerateRunes().Any(IsMark) || Markup.IsMatch(plain) || Unread.IsMatch(Labels(plain)))
        {
            return null;
        }

        var text = Labels(heading).ToLowerInvariant();
        return string.Concat(text.EnumerateRunes().Where(IsKept)).Replace(' ', '-');
    }

    // Each link gives way to its label.
    private static string Labels(string text) => CodeOrLink.Replace(
        text, match => match.Groups["code"].Success ? match.Value : match.Groups["label"].Value);

    private static bool IsMark(Rune sign) => Rune.GetUnicodeCategory(sign)
        is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    private static bool IsKept(Rune sign) => Rune.IsLetterOrDigit(sign) || sign.Value is '_' or '-' or ' ';
}
