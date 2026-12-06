namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-508: the numbers of CatalogConstraintKind are a contract (the source comment says a member is appended so the
// earlier values keep their numbers), so each one is written here by hand, taken from the commit that introduced it
// and never read back from the enum: PrimaryKey, ForeignKey, Unique and Check 0 to 3 (3ed774ac), Exclusion 4 and
// ConstraintTrigger 5 (06faf1b9), NotNull 6 (d1a0bad1). Both directions are pinned, so a swap of two members, a
// rename and an insertion before the last member (which moves the later ones) are red. A member appended after
// NotNull stays green by design: it is the lawful change the comment prescribes, so no count of the members is
// pinned.
public sealed class CatalogConstraintKindNumberTests
{
    public static TheoryData<string, int> Numbers => new()
    {
        { "PrimaryKey", 0 },
        { "ForeignKey", 1 },
        { "Unique", 2 },
        { "Check", 3 },
        { "Exclusion", 4 },
        { "ConstraintTrigger", 5 },
        { "NotNull", 6 },
    };

    [Theory(DisplayName = "a name of CatalogConstraintKind has the number of its introducing commit")]
    [MemberData(nameof(Numbers))]
    public void Name_has_its_number(string name, int number) =>
        Assert.Equal(number, (int)Enum.Parse<CatalogConstraintKind>(name));

    [Theory(DisplayName = "a number of CatalogConstraintKind names the member of its introducing commit")]
    [MemberData(nameof(Numbers))]
    public void Number_has_its_name(string name, int number) =>
        Assert.Equal(name, Enum.GetName(typeof(CatalogConstraintKind), number));
}
