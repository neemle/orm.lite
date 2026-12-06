using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// ORML-376 (section 803 FULL, F6-A2): the refusal of a long name is made before the writer ever sees the name, so it is
// the message the user reads and the log keeps. It must not repeat a character a name cannot carry.
public sealed class IdentifierTooLongMessageTests
{
    [Theory(DisplayName = "a refusal of a long name never echoes a character a name cannot carry")]
    [InlineData(0)]
    [InlineData(0x1B)]
    [InlineData(0x7F)]
    [InlineData(0x202E)]
    [InlineData(0xD800)]
    public void The_refusal_does_not_echo_an_unsafe_character(int unit)
    {
        var name = new string('a', 63) + (char)unit;

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => StatementCompiler.Compile(new Delete(new TableRef(name)), PostgresProvider.Instance,
                StatementKind.Write));

        Assert.DoesNotContain(((char)unit).ToString(), refusal.Message, StringComparison.Ordinal);
        Assert.Contains($"U+{unit:X4}", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a whole surrogate pair (an emoji) in a refused name is shown as itself, and Name stays raw")]
    public void A_whole_surrogate_pair_is_shown_as_itself()
    {
        var name = new string('t', 63) + "\U0001F600";

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => StatementCompiler.Compile(new Select([new ColumnRef("a")], new TableRef(name)),
                PostgresProvider.Instance, StatementKind.Read));

        Assert.Contains("\U0001F600", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(name, refusal.Name);
    }
}
