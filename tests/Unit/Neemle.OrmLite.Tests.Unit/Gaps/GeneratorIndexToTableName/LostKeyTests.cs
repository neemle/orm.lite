namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: a [Key] the generator cannot map is refused by name and takes the keyed members with it.
public sealed class LostKeyTests
{
    private static string Source(string key) => IndexRun.Usings
        + "[Table(\"user_account\")] public class UserAccount { public Guid Id { get; set; } " + key + " }";

    private static string Lost(string source, string cause, string fix) => IndexRun.Error(
        IndexRun.At(source, " ", "AccountCode"), "ORMLITE023",
        "Property 'UserAccount.AccountCode' cannot be handled by the generated code: it is a [Key] but " + cause
        + "; the property is not mapped, and with a key lost no keyed get, update or delete is generated for the "
        + "entity. " + fix + ", or mark the property [NotAColumn]");

    private static IEnumerable<string> Keyed(IndexOutcome run) => run.MethodNames("UserAccountOrm")
        .Where(name => name is "GetAsync" or "UpdateAsync" or "DeleteAsync");

    [Theory]
    [InlineData("private", "private")]
    [InlineData("protected", "protected")]
    [InlineData("internal", "internal")]
    [InlineData("protected internal", "protected internal")]
    [InlineData("private protected", "private protected")]
    public void A_key_that_is_not_public_names_its_access(string declared, string named)
    {
        var source = Source("[Key] " + declared + " Guid AccountCode { get; set; }");

        var run = IndexRun.Generate(source);

        run.Reports(Lost(source, "it is declared " + named + " and only public properties are mapped",
            "Make it public"));
        Assert.Empty(Keyed(run));
    }

    [Theory]
    [InlineData("{ get; }",
        "it has no set accessor (it is get-only, or its setter is private, or it is declared in another assembly where "
        + "the setter is not accessible), so the generated code cannot assign it when it reads a row",
        "Give it a public set or init accessor")]
    [InlineData("{ set { } }",
        "it has no get accessor, so the generated code cannot read it when it writes a row",
        "Give it a public get accessor")]
    public void A_key_without_an_accessor_names_the_missing_one(string accessors, string cause, string fix)
    {
        var source = Source("[Key] public Guid AccountCode " + accessors);

        var run = IndexRun.Generate(source);

        run.Reports(Lost(source, cause, fix));
        Assert.Empty(Keyed(run));
    }

    [Theory]
    [InlineData("[Key] public static Guid AccountCode { get; set; }")]
    [InlineData("[Key, NotAColumn] private Guid AccountCode { get; set; }")]
    [InlineData("private Guid AccountCode { get; set; }")]
    public void A_member_that_is_no_lost_key_leaves_the_keyed_members(string member)
    {
        var plain = Keyed(IndexRun.Generate(Source(""))).ToList();

        var run = IndexRun.Generate(Source(member));

        run.Reports();
        Assert.NotEmpty(plain);
        IndexRun.InOrder(plain, Keyed(run));
    }
}
