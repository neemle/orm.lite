namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: the relation loading policy of an entity, and the loader written for a nullable reference.
public sealed class RelationPolicyTests
{
    private const string Limits = "[RelationLoadLimits(MaxDepth = 1, MaxPaths = 2, MaxNodes = 3, MaxRoots = 4, "
        + "MaxRelatedRows = 5, MaxStatements = 6)] ";

    private const string Team = "[Table(\"team\")] public class Team { public Guid Id { get; set; } }\n";

    private static string Account(string members, string onClass = "", string table = "[Table(\"user_account\")] ") =>
        onClass + table + "public class UserAccount { public Guid Id { get; set; } " + members + "}\n";

    private static string Source(string account, string others = Team) => IndexRun.Usings + account + others;

    private static string Reference(string attribute) =>
        "public Guid TeamId { get; set; } " + attribute + "public Team? Team { get; set; } ";

    private static string Registration(string entity, params string[] policies) =>
        "internal static void RegisterPolicies() { global::Neemle.OrmLite.RelationPolicies.Register<global::Fixture."
        + entity + ">(new global::Neemle.OrmLite.GraphLimits(new global::Neemle.OrmLite.GraphTraversalLimits(1, 2, 3), "
        + "new global::Neemle.OrmLite.GraphWorkLimits(4, 5, 6))" + string.Concat(policies.Select(p => ", " + p))
        + "); }";

    private static string For(string entity, string path, string mode) =>
        "global::Neemle.OrmLite.RelationPolicy<global::Fixture." + entity + ">.For(Paths." + path
        + ", global::Neemle.OrmLite.RelationLoadMode." + mode + ")";

    private static void Registers(IndexOutcome run, string entity, params string[] policies) => Assert.Equal(
        IndexRun.Flat(Registration(entity, policies)), run.Method(entity + "Orm", "RegisterPolicies"));

    private static bool Registered(IndexOutcome run) =>
        run.MethodNames("UserAccountOrm").Contains("RegisterPolicies");

    private static string Invalid(string where, string navigation, string reason) => IndexRun.Error(
        where, "ORMLITE037", "Relation policy 'global::Fixture.UserAccount." + navigation + "' is invalid: " + reason);

    private const string Mode = "invalid or conflicting relation load mode";

    private const string Bounds = "all six positive named load limits are required";

    private const string Unbound = "navigation has no supported graph binding";

    [Theory]
    [InlineData("Explicit")]
    [InlineData("Eager")]
    [InlineData("Lazy")]
    public void A_declared_mode_is_registered_with_the_limits(string mode)
    {
        var run = IndexRun.Generate(Source(Account(
            Reference("[RelationLoad(RelationLoadMode." + mode + ")] "), Limits)));

        run.Reports();
        Registers(run, "UserAccount", For("UserAccount", "Team", mode));
    }

    [Theory]
    [InlineData("[RelationLoad((RelationLoadMode)7)] ", null)]
    [InlineData("[RelationLoad((RelationLoadMode)(-1))] ", null)]
    [InlineData("[RelationLoad((RelationLoadMode)3)] ", null)]
    [InlineData("[RelationLoad] ", "CS7036")]
    [InlineData("[RelationLoad(RelationLoadMode.Eager), RelationLoad(RelationLoadMode.Lazy)] ", "CS0579")]
    public void A_mode_that_is_not_one_declared_value_is_refused(string attribute, string? inputError)
    {
        var source = Source(Account(Reference(attribute), Limits));

        var run = IndexRun.Generate(source, inputError is null ? [] : [inputError]);

        run.Reports(Invalid(IndexRun.At(source, "Team? ", "Team"), "Team", Mode));
        Assert.False(Registered(run));
    }

    [Theory]
    [InlineData("", "RelationLoadMode.Eager", null)]
    [InlineData("", "RelationLoadMode.Lazy", null)]
    [InlineData("[RelationLoadLimits(MaxDepth = 1, MaxPaths = 2, MaxNodes = 3, MaxRoots = 4, MaxRelatedRows = 5)] ",
        "RelationLoadMode.Eager", null)]
    [InlineData("[RelationLoadLimits(MaxDepth = 1, MaxPaths = 2, MaxNodes = 3, MaxRoots = 4, MaxRelatedRows = 5, "
        + "MaxStatements = 0)] ", "RelationLoadMode.Eager", null)]
    [InlineData("[RelationLoadLimits(MaxDepth = -1, MaxPaths = 2, MaxNodes = 3, MaxRoots = 4, MaxRelatedRows = 5, "
        + "MaxStatements = 6)] ", "RelationLoadMode.Explicit", null)]
    [InlineData(Limits + Limits, "RelationLoadMode.Eager", "CS0579")]
    public void Limits_that_are_not_all_six_positive_are_refused(string limits, string mode, string? inputError)
    {
        var source = Source(Account(Reference("[RelationLoad(" + mode + ")] "), limits));

        var run = IndexRun.Generate(source, inputError is null ? [] : [inputError]);

        run.Reports(Invalid(IndexRun.At(source, "class ", "UserAccount"), "UserAccount", Bounds));
        Assert.False(Registered(run));
    }

    [Fact]
    public void Explicit_loading_without_limits_registers_nothing()
    {
        var run = IndexRun.Generate(Source(Account(Reference("[RelationLoad(RelationLoadMode.Explicit)] "))));

        run.Reports();
        Assert.False(Registered(run));
    }

    [Fact]
    public void Limits_without_a_declared_mode_are_registered_alone()
    {
        var run = IndexRun.Generate(Source(Account(Reference(""), Limits)));

        run.Reports();
        Registers(run, "UserAccount");
    }

    [Fact]
    public void An_unresolved_class_attribute_declares_no_policy()
    {
        var run = IndexRun.Generate(Source(Account(Reference(""), "[Missing] ")), "CS0246", "CS0246");

        run.Reports();
        Assert.False(Registered(run));
    }

    [Fact]
    public void A_collection_and_a_many_to_many_take_a_mode()
    {
        var run = IndexRun.Generate(Source(
            Account("[RelationLoad(RelationLoadMode.Lazy)] public List<LoginRecord> LoginRecords { get; set; } = new(); "
                + "[RelationLoad(RelationLoadMode.Eager), ManyToMany(\"account_team\", \"user_account_id\", \"team_id\")] "
                + "public List<Team> Teams { get; set; } = new(); ", Limits),
            Team + "[Table(\"login_record\")] public class LoginRecord { public Guid Id { get; set; } "
            + "public Guid UserAccountId { get; set; } }"));

        run.Reports();
        Registers(run, "UserAccount",
            For("UserAccount", "LoginRecords", "Lazy"), For("UserAccount", "Teams", "Eager"));
    }

    [Fact]
    public void A_mode_on_a_member_that_is_no_navigation_is_refused()
    {
        var source = Source(Account(
            "[RelationLoad(RelationLoadMode.Eager)] public string NickName { get; set; } = \"\"; ", Limits));

        var run = IndexRun.Generate(source);

        run.Reports(Invalid(IndexRun.At(source, "string ", "NickName"), "NickName", Unbound));
    }

    [Fact]
    public void A_navigation_to_an_entity_without_a_key_takes_no_mode()
    {
        var source = Source(
            Account(Reference("[RelationLoad(RelationLoadMode.Eager)] "), Limits),
            "[Table(\"team\")] public class Team { public string Name { get; set; } = \"\"; }");

        var run = IndexRun.Generate(source);

        run.Reports(
            IndexRun.Error(IndexRun.At(source, "class ", "UserAccount"), "ORMLITE026",
                "Navigation 'UserAccount.Team' cannot be loaded: 'Team' has no key property, so there is no get by key "
                + "to load it with. No LoadTeamAsync is generated for it."),
            Invalid(IndexRun.At(source, "Team? ", "Team"), "Team", Unbound));
    }

    [Fact]
    public void An_entity_without_a_key_takes_no_mode()
    {
        var source = Source("[Table(\"user_account\")] " + Limits + "public class UserAccount { "
            + Reference("[RelationLoad(RelationLoadMode.Eager)] ") + "}\n");

        var run = IndexRun.Generate(source);

        run.Reports(Invalid(IndexRun.At(source, "Team? ", "Team"), "Team", Unbound));
    }

    private static readonly string[] Members =
    [
        "Map", "Values", "Column", "Query", "RegisterGraph", "InsertAsync", "UpdateAsync", "DeleteAsync",
        "InsertAsync", "GetAsync", "GetAsync", "UpdateAsync", "DeleteAsync",
    ];

    private static string Unbraced(string navigation, string key, string method) =>
        "public static async global::System.Threading.Tasks.Task " + method + "("
        + "global::Neemle.OrmLite.OrmContext db, global::System.Data.Common.DbConnection conn, "
        + "global::Fixture.UserAccount e, global::Neemle.OrmLite.RelationReadOptions options, "
        + "global::System.Threading.CancellationToken ct = default) { ct.ThrowIfCancellationRequested(); "
        + "if (e." + key + " is null) e." + navigation + " = null; else e." + navigation
        + " = await TeamOrm.GetAsync(db, conn, e." + key + ".Value, options, ct); }";

    private static string Options(IndexOutcome run, string method) => run.Method(
        "UserAccountOrm", method, "global::Neemle.OrmLite.OrmContext", "global::System.Data.Common.DbConnection",
        "global::Fixture.UserAccount", "global::Neemle.OrmLite.RelationReadOptions",
        "global::System.Threading.CancellationToken");

    [Theory]
    [InlineData("Team", "TeamId", "LoadTeamAsync")]
    [InlineData("@from", "@partial", "LoadfromAsync")]
    [InlineData("@event", "@class", "LoadeventAsync")]
    public void A_nullable_reference_of_an_unmanaged_entity_is_the_last_member(
        string navigation, string key, string method)
    {
        var run = IndexRun.Generate(Source(Account(
            "public Guid? " + key + " { get; set; } [Reference(\"" + key.TrimStart('@') + "\")] public Team? "
                + navigation + " { get; set; } ",
            table: "[Table(\"user_account\", Managed = false)] ")));

        run.Reports();
        IndexRun.InOrder([.. Members, method, "GetAsync", "GetAsync", method], run.MethodNames("UserAccountOrm"));
        Assert.Equal(IndexRun.Flat(Unbraced(navigation, key, method)), Options(run, method));
    }

    [Fact]
    public void A_nullable_reference_of_a_managed_entity_stands_before_the_save_registration()
    {
        var run = IndexRun.Generate(Source(Account("public Guid? TeamId { get; set; } public Team? Team { get; set; } ")));

        run.Reports();
        IndexRun.InOrder(
            [.. Members, "LoadTeamAsync", "GetAsync", "GetAsync", "LoadTeamAsync", "RegisterSave"],
            run.MethodNames("UserAccountOrm"));
        Assert.Equal(IndexRun.Flat(Unbraced("Team", "TeamId", "LoadTeamAsync")), Options(run, "LoadTeamAsync"));
    }

    [Fact]
    public void A_mode_on_a_keyword_navigation_names_its_path()
    {
        var run = IndexRun.Generate(Source(Account(
            "public Guid TeamId { get; set; } [RelationLoad(RelationLoadMode.Eager), Reference(\"TeamId\")] "
            + "public Team? @event { get; set; } ", Limits)));

        run.Reports();
        Registers(run, "UserAccount", For("UserAccount", "@event", "Eager"));
    }
}
