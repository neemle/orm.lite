namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: how a one-to-one navigation is read, and the loaders written for both ends of a pair.
public sealed class OneToOneDeclarationTests
{
    private const string Marks = "[OneToOne(\"BadgeId\", \"AccountOwner\"), OneToOneUnique(\"ux_owner_badge\"), "
        + "ForeignKey(\"fk_owner_badge\", ReferentialAction.Restrict)] ";

    private const string Navigation = "public StaffBadge? Badge { get; set; } ";

    private const string Key = "public Guid? BadgeId { get; set; } ";

    private const string Inverse =
        "[InverseOneToOne(\"Badge\")] public AccountOwner? AccountOwner { get; set; } ";

    private static string Source(string members, string inverse = Inverse) => IndexRun.Usings
        + "[Table(\"account_owner\")] public class AccountOwner { public Guid Id { get; set; } " + members + "}\n"
        + "[Table(\"staff_badge\")] public class StaffBadge { public Guid Id { get; set; } " + inverse + "}\n";

    private static string Refused(string source, string before, string navigation, string owner, string reason) =>
        IndexRun.Error(
            IndexRun.At(source, before, navigation), "ORMLITE036",
            "One-to-one navigation '" + owner + "." + navigation + "': " + reason
            + ". The generated schema baseline is withheld.");

    private static string InverseRefused(string source, string before = "AccountOwner? ") =>
        Refused(source, before, "AccountOwner", "StaffBadge", "InvalidInverse");

    private static void Withholds(IndexOutcome run, params string[] diagnostics)
    {
        run.Reports(diagnostics);
        Assert.Empty(run.Calls("OneToOne"));
        Assert.False(run.Declares("FixtureSchema"));
    }

    [Theory]
    [InlineData("public StaffBadge Badge { get; set; } = null!; ", "StaffBadge ")]
    [InlineData("public StaffBadge? Badge { get; init; } ", "StaffBadge? ")]
    [InlineData("public StaffBadge? Badge { private get; set; } ", "StaffBadge? ")]
    [InlineData("public StaffBadge? Badge { get; } ", "StaffBadge? ")]
    public void A_navigation_a_loader_cannot_assign_is_refused(string navigation, string before)
    {
        var source = Source(Marks + navigation + Key);

        var run = IndexRun.Generate(source);

        Withholds(run, Refused(source, before, "Badge", "AccountOwner", "InvalidNullability"), InverseRefused(source));
    }

    [Theory]
    [InlineData("[NotAColumn] ", "")]
    [InlineData("[InverseOneToOne(\"AccountOwner\")] ", "")]
    [InlineData("[CalculatedLower(\"Code\")] ", "public string Code { get; set; } = \"\"; ")]
    [InlineData("[ManyToMany(\"owner_badge\", \"owner_id\", \"badge_id\")] ", "")]
    [InlineData("[Reference(\"OtherId\")] ", "public Guid? OtherId { get; set; } ")]
    public void A_navigation_with_a_mark_that_contradicts_the_pair_is_refused(string mark, string member)
    {
        var source = Source(Marks + mark + Navigation + Key + member);

        var run = IndexRun.Generate(source);

        var refusal = IndexRun.Error(IndexRun.At(source, "StaffBadge? ", "Badge"), "ORMLITE036",
            "One-to-one navigation 'AccountOwner.Badge': ");
        Assert.Collection(run.Diagnostics,
            first => Assert.StartsWith(refusal, first, StringComparison.Ordinal),
            second => Assert.Equal(InverseRefused(source), second));
        Assert.Empty(run.Calls("OneToOne"));
    }

    private static string Pair(string key = "BadgeId", string column = "badge_id", string navigation = "Badge",
        string inverse = "AccountOwner") =>
        "OneToOne (new global::Neemle.OrmLite.OneToOneDescriptor("
        + "new global::Neemle.OrmLite.OneToOneOwner(\"global::Fixture.AccountOwner\", \"" + key + "\", \"" + column
        + "\"), new global::Neemle.OrmLite.OneToOneTarget(\"global::Fixture.StaffBadge\", \"id\", \"" + navigation
        + "\", \"" + inverse + "\"), new global::Neemle.OrmLite.OneToOneConstraints(\"fk_owner_badge\", "
        + "\"ux_owner_badge\", Nodes.ReferentialAction.Restrict)))";

    [Fact]
    public void A_reference_mark_that_names_the_same_foreign_key_keeps_the_pair()
    {
        var run = IndexRun.Generate(Source(Marks + "[Reference(\"BadgeId\")] " + Navigation + Key));

        run.Reports();
        IndexRun.InOrder([IndexRun.Flat(Pair())], run.Calls("OneToOne").Select(IndexRun.Flat));
    }

    [Fact]
    public void A_unique_name_on_its_own_is_an_inverse_that_nothing_owns()
    {
        var source = Source(Marks + Navigation + Key
            + "[OneToOneUnique(\"ux_lone\")] public StaffBadge? Lone { get; set; } ");

        var run = IndexRun.Generate(source);

        Withholds(run, Refused(source, "StaffBadge? ", "Lone", "AccountOwner", "InvalidInverse"));
    }

    [Theory]
    [InlineData("[InverseOneToOne(\"Badge\")] public AccountOwner[]? AccountOwner { get; set; } ", "AccountOwner[]? ")]
    [InlineData("[InverseOneToOne(null!)] public AccountOwner? AccountOwner { get; set; } ", "AccountOwner? ")]
    public void An_inverse_without_a_type_or_a_name_is_refused_on_both_sides(string inverse, string before)
    {
        var source = Source(Marks + Navigation + Key, inverse);

        var run = IndexRun.Generate(source);

        Withholds(run, Refused(source, "StaffBadge? ", "Badge", "AccountOwner", "InvalidInverse"),
            InverseRefused(source, before));
    }

    [Fact]
    public void A_navigation_to_an_array_is_outside_the_supported_schema()
    {
        var source = Source("[OneToOne(\"BadgeId\", \"AccountOwner\")] public StaffBadge[]? Badge { get; set; } " + Key);

        var run = IndexRun.Generate(source);

        Withholds(run, Refused(source, "StaffBadge[]? ", "Badge", "AccountOwner", "UnsupportedSchema"),
            InverseRefused(source));
    }

    [Fact]
    public void A_null_foreign_key_name_is_no_column()
    {
        var source = Source(Marks.Replace("OneToOne(\"BadgeId\"", "OneToOne(null!") + Navigation + Key);

        var run = IndexRun.Generate(source);

        Withholds(run,
            Refused(source, "StaffBadge? ", "Badge", "AccountOwner", "UnmappedForeignKey"),
            InverseRefused(source),
            IndexRun.Error(IndexRun.At(source, "class ", "AccountOwner"), "ORMLITE026",
                "Navigation 'AccountOwner.Badge' cannot be loaded: its foreign key '' is not a mapped property of "
                + "'AccountOwner'. Add that property, name the key property with [Reference(\"...\")] on the "
                + "navigation, or mark the navigation [NotAColumn]. No LoadBadgeAsync is generated for it."),
            IndexRun.Error(
                IndexRun.At(source, "OneToOneUnique(\"ux_owner_badge\"), ",
                    "ForeignKey(\"fk_owner_badge\", ReferentialAction.Restrict)"),
                "ORMLITE035",
                "Foreign key on 'account_owner.Badge': UnmappedColumn. The generated schema baseline is withheld."));
    }

    private static string Loader(string owner, string navigation, bool unit, string absent, string direction,
        string target, string column, string key)
    {
        var second = unit ? "global::Neemle.OrmLite.UnitOfWork unit" : "global::System.Data.Common.DbConnection conn";
        var scope = unit ? "db, unit.Connection, unit.Transaction" : "db, conn, null";
        return "public static async global::System.Threading.Tasks.Task Load" + navigation.TrimStart('@') + "Async("
            + "global::Neemle.OrmLite.OrmContext db, " + second + ", global::Fixture." + owner + " e, "
            + "global::System.Threading.CancellationToken ct = default) { "
            + "global::Neemle.OrmLite.OneToOneReadGuard.Require(e, \"" + navigation.TrimStart('@') + "\"); "
            + "ct.ThrowIfCancellationRequested(); " + absent
            + "var value = await global::Neemle.OrmLite.OneToOneRows.ReadAsync("
            + "new global::Neemle.OrmLite.OneToOneReadScope(" + scope + "), "
            + "new global::Neemle.OrmLite.OneToOneLookup<global::Fixture." + target + ", global::System.Guid>("
            + "new global::Neemle.OrmLite.OneToOneLookupTarget(" + target + "Orm.Descriptor, \"" + column + "\", \""
            + navigation.TrimStart('@') + "\", global::Neemle.OrmLite.OneToOneDirection." + direction + "), " + key
            + ", " + target + "Orm.Map), ct); e." + navigation + " = value; }";
    }

    private static void Loads(IndexOutcome run, string owner, string navigation, string absent, string direction,
        string target, string column, string key)
    {
        foreach (var (unit, second) in new[]
                 {
                     (false, "global::System.Data.Common.DbConnection"), (true, "global::Neemle.OrmLite.UnitOfWork"),
                 })
            Assert.Equal(
                IndexRun.Flat(Loader(owner, navigation, unit, absent, direction, target, column, key)),
                run.Method(owner + "Orm", "Load" + navigation.TrimStart('@') + "Async",
                    "global::Neemle.OrmLite.OrmContext", second, "global::Fixture." + owner,
                    "global::System.Threading.CancellationToken"));
    }

    private static string Absent(string key, string navigation) =>
        "if (e." + key + " is null) { e." + navigation + " = null; return; } ";

    [Fact]
    public void Both_ends_load_through_a_connection_and_through_a_unit_of_work()
    {
        var run = IndexRun.Generate(Source(Marks + Navigation + Key));

        run.Reports();
        Loads(run, "AccountOwner", "Badge", Absent("BadgeId", "Badge"), "OwnerToPrincipal", "StaffBadge", "id",
            "e.BadgeId.Value");
        Loads(run, "StaffBadge", "AccountOwner", "", "PrincipalToOwner", "AccountOwner", "badge_id", "e.Id!");
    }

    [Fact]
    public void A_required_foreign_key_is_looked_up_without_a_null_test()
    {
        var run = IndexRun.Generate(Source(Marks + Navigation + "public Guid BadgeId { get; set; } "));

        run.Reports();
        Loads(run, "AccountOwner", "Badge", "", "OwnerToPrincipal", "StaffBadge", "id", "e.BadgeId!");
    }

    [Fact]
    public void Keyword_names_are_escaped_in_both_loaders()
    {
        var run = IndexRun.Generate(Source(
            Marks.Replace("OneToOne(\"BadgeId\", \"AccountOwner\")", "OneToOne(\"class\", \"static\")")
                + "public StaffBadge? @event { get; set; } public Guid? @class { get; set; } ",
            "[InverseOneToOne(\"event\")] public AccountOwner? @static { get; set; } "));

        run.Reports();
        IndexRun.InOrder([IndexRun.Flat(Pair("class", "class", "event", "static"))],
            run.Calls("OneToOne").Select(IndexRun.Flat));
        Loads(run, "AccountOwner", "@event", Absent("@class", "@event"), "OwnerToPrincipal", "StaffBadge", "id",
            "e.@class.Value");
        Loads(run, "StaffBadge", "@static", "", "PrincipalToOwner", "AccountOwner", "class", "e.Id!");
    }
}
