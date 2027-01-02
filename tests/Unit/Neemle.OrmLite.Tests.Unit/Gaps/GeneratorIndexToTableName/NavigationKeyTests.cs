namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: which key types a navigation loader accepts, and when a second report is withheld.
public sealed class NavigationKeyTests
{
    private static string Parent(string foreignKey, string key) => IndexRun.Usings
        + "[Table(\"home_team\")] public class HomeTeam { public " + key + " Id { get; set; } = default!; }\n"
        + "[Table(\"team_player\")] public class TeamPlayer { public Guid Id { get; set; } "
        + "public " + foreignKey + " HomeTeamId { get; set; } = default!; public HomeTeam? HomeTeam { get; set; } }";

    private static string Children(string inverse, string key) => IndexRun.Usings
        + "[Table(\"home_team\")] public class HomeTeam { public " + key + " Id { get; set; } = default!; "
        + "public List<TeamPlayer> TeamPlayers { get; set; } = new(); }\n"
        + "[Table(\"team_player\")] public class TeamPlayer { public Guid Id { get; set; } "
        + "public " + inverse + " HomeTeamId { get; set; } = default!; }";

    private static string Unloadable(string source, string entity, string navigation, string reason) => IndexRun.Error(
        IndexRun.At(source, "class ", entity), "ORMLITE026",
        "Navigation '" + entity + "." + navigation + "' cannot be loaded: " + reason + ". No Load" + navigation
        + "Async is generated for it.");

    private static bool Loads(IndexOutcome run, string type, string navigation) =>
        run.MethodNames(type).Contains("Load" + navigation + "Async");

    private static void LoadsParent(IndexOutcome run) => Assert.Equal(
        IndexRun.Flat("public static async global::System.Threading.Tasks.Task LoadHomeTeamAsync("
            + "global::Neemle.OrmLite.OrmContext db, global::System.Data.Common.DbConnection conn, "
            + "global::Fixture.TeamPlayer e) { e.HomeTeam = await HomeTeamOrm.GetAsync(db, conn, e.HomeTeamId); }"),
        run.Method("TeamPlayerOrm", "LoadHomeTeamAsync", "global::Neemle.OrmLite.OrmContext",
            "global::System.Data.Common.DbConnection", "global::Fixture.TeamPlayer"));

    private static void LoadsChildren(IndexOutcome run) => Assert.Equal(
        IndexRun.Flat("public static async global::System.Threading.Tasks.Task LoadTeamPlayersAsync("
            + "global::Neemle.OrmLite.OrmContext db, global::Fixture.HomeTeam e) { e.TeamPlayers = "
            + "await TeamPlayerOrm.Query(db).Where(c => c.HomeTeamId == e.Id).ToListAsync(); }"),
        run.Method("HomeTeamOrm", "LoadTeamPlayersAsync", "global::Neemle.OrmLite.OrmContext",
            "global::Fixture.HomeTeam"));

    [Theory]
    [InlineData("int", "int")]
    [InlineData("int", "long")]
    [InlineData("int", "double")]
    [InlineData("int", "decimal")]
    [InlineData("long", "double")]
    [InlineData("long", "decimal")]
    public void A_foreign_key_that_widens_to_the_key_is_loaded(string foreignKey, string key)
    {
        var run = IndexRun.Generate(Parent(foreignKey, key));

        run.Reports();
        LoadsParent(run);
    }

    [Theory]
    [InlineData("long", "int")]
    [InlineData("int", "string")]
    [InlineData("string", "int")]
    [InlineData("double", "decimal")]
    [InlineData("decimal", "double")]
    [InlineData("string", "long")]
    public void A_foreign_key_that_does_not_widen_to_the_key_is_refused(string foreignKey, string key)
    {
        var source = Parent(foreignKey, key);

        var run = IndexRun.Generate(source);

        run.Reports(Unloadable(source, "TeamPlayer", "HomeTeam",
            "its foreign key 'HomeTeamId' is " + foreignKey + " but the key 'Id' of 'HomeTeam' is " + key));
        Assert.False(Loads(run, "TeamPlayerOrm", "HomeTeam"));
    }

    [Theory]
    [InlineData("int", "long")]
    [InlineData("int", "double")]
    [InlineData("long", "decimal")]
    public void A_collection_whose_inverse_key_widens_to_the_key_is_loaded(string inverse, string key)
    {
        var run = IndexRun.Generate(Children(inverse, key));

        run.Reports();
        LoadsChildren(run);
    }

    [Theory]
    [InlineData("double", "decimal")]
    [InlineData("string", "int")]
    public void A_collection_whose_inverse_key_compares_with_no_key_is_refused(string inverse, string key)
    {
        var source = Children(inverse, key);

        var run = IndexRun.Generate(source);

        run.Reports(Unloadable(source, "HomeTeam", "TeamPlayers",
            "the inverse key 'HomeTeamId' of 'TeamPlayer' is " + inverse + " but the key 'Id' of 'HomeTeam' is " + key));
        Assert.False(Loads(run, "HomeTeamOrm", "TeamPlayers"));
    }

    private const string Team = "[Table(\"home_team\")] public class HomeTeam { public Guid Id { get; set; } }\n";

    private static string Required(string player) => IndexRun.Usings + Team
        + "[Table(\"team_player\")] public class TeamPlayer { public Guid Id { get; set; } " + player + " }";

    private static string Unassignable(string source, string before, string member) => IndexRun.Error(
        IndexRun.At(source, before, member), "ORMLITE023",
        "Property 'TeamPlayer." + member + "' cannot be handled by the generated code: it is required, but the "
        + "generated code cannot populate it from a row, so no row of the entity can be read and its Map throws "
        + "NotSupportedException. Make it a mapped column, drop required, or give the parameterless constructor "
        + "[SetsRequiredMembers]");

    [Fact]
    public void A_refused_required_navigation_is_not_reported_again_for_its_missing_key()
    {
        var source = Required("public required HomeTeam HomeTeam { get; set; }");

        var run = IndexRun.Generate(source);

        run.Reports(Unassignable(source, "required HomeTeam ", "HomeTeam"));
    }

    [Fact]
    public void A_refusal_of_another_member_does_not_silence_a_missing_key()
    {
        var source = Required("public required HomeTeam Coach { get; set; } public Guid CoachId { get; set; } "
            + "public HomeTeam? HomeTeam { get; set; }");

        var run = IndexRun.Generate(source);

        run.Reports(
            Unassignable(source, "required HomeTeam ", "Coach"),
            Unloadable(source, "TeamPlayer", "HomeTeam",
                "its foreign key 'HomeTeamId' is not a mapped property of 'TeamPlayer'. Add that property, name the "
                + "key property with [Reference(\"...\")] on the navigation, or mark the navigation [NotAColumn]"));
    }
}
