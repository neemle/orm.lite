namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: what makes a one-to-one pair, each refusal from the accepted pair with one thing changed.
public sealed class OneToOnePairTests
{
    private const string Navigation = "[OneToOne(\"BadgeId\", \"AccountOwner\"), OneToOneUnique(\"ux_owner_badge\"), "
        + "ForeignKey(\"fk_owner_badge\", ReferentialAction.Restrict)] public StaffBadge? Badge { get; set; } ";

    private const string Key = "public Guid? BadgeId { get; set; } ";

    private const string Inverse =
        "[InverseOneToOne(\"Badge\")] public AccountOwner? AccountOwner { get; set; } ";

    private static string Owner(string members, string onClass = "", string id = "public Guid Id { get; set; } ") =>
        onClass + "[Table(\"account_owner\")] public class AccountOwner { " + id + members + "}\n";

    private static string Badge(string members, string id = "public Guid Id { get; set; } ") =>
        "[Table(\"staff_badge\")] public class StaffBadge { " + id + members + "}\n";

    private static string Source(string owner, string badge, string extra = "") =>
        IndexRun.Usings + owner + badge + extra;

    private static string Paired(string action = "Restrict", string unique = "ux_owner_badge") =>
        "OneToOne (new global::Neemle.OrmLite.OneToOneDescriptor("
        + "new global::Neemle.OrmLite.OneToOneOwner(\"global::Fixture.AccountOwner\", \"BadgeId\", \"badge_id\"), "
        + "new global::Neemle.OrmLite.OneToOneTarget(\"global::Fixture.StaffBadge\", \"id\", \"Badge\", "
        + "\"AccountOwner\"), new global::Neemle.OrmLite.OneToOneConstraints(\"fk_owner_badge\", \"" + unique + "\", "
        + "Nodes.ReferentialAction." + action + ")))";

    private static void Accepts(IndexOutcome run, params string[] pairs)
    {
        run.Reports();
        IndexRun.InOrder(pairs.Select(IndexRun.Flat), run.Calls("OneToOne").Select(IndexRun.Flat));
    }

    private static string Refused(
        string source, string before, string navigation, string owner, string reason) => IndexRun.Error(
        IndexRun.At(source, before, navigation), "ORMLITE036",
        "One-to-one navigation '" + owner + "." + navigation + "': " + reason
        + ". The generated schema baseline is withheld.");

    private static string BadgeRefused(string source, string reason) => Refused(source, "StaffBadge? ", "Badge", "AccountOwner", reason);

    private static string OwnerRefused(string source, string reason) =>
        Refused(source, "AccountOwner? ", "AccountOwner", "StaffBadge", reason);

    private static void Withholds(IndexOutcome run, params string[] diagnostics)
    {
        run.Reports(diagnostics);
        Assert.Empty(run.Calls("OneToOne"));
        Assert.False(run.Declares("FixtureSchema"));
    }

    [Theory]
    [InlineData("NoAction")]
    [InlineData("Restrict")]
    [InlineData("Cascade")]
    [InlineData("SetNull")]
    public void The_pair_is_described_with_its_delete_action(string action)
    {
        var run = IndexRun.Generate(Source(
            Owner(Navigation.Replace("ReferentialAction.Restrict", "ReferentialAction." + action) + Key),
            Badge(Inverse)));

        Accepts(run, Paired(action));
    }

    [Theory]
    [InlineData("public Team? Team { get; set; } public Guid TeamId { get; set; } ")]
    [InlineData("[ForeignKey(\"fk_owner_team\", ReferentialAction.Cascade)] public Team? Team { get; set; } "
        + "public Guid TeamId { get; set; } ")]
    public void Another_navigation_of_the_owner_does_not_disturb_the_pair(string members)
    {
        var run = IndexRun.Generate(Source(Owner(Navigation + Key + members), Badge(Inverse),
            "[Table(\"team\")] public class Team { public Guid Id { get; set; } }"));

        Accepts(run, Paired());
    }

    [Fact]
    public void A_link_key_mark_on_the_navigation_is_not_taken_as_its_constraint()
    {
        var source = Source(
            Owner("[LinkForeignKey(LinkForeignKeyEnd.Source, \"fk_owner_link\", ReferentialAction.Cascade)] "
                + Navigation + Key),
            Badge(Inverse));

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "[", "LinkForeignKey(LinkForeignKeyEnd.Source, \"fk_owner_link\", "
                + "ReferentialAction.Cascade)"),
            "ORMLITE035",
            "Foreign key on 'account_owner.Badge': UnknownRelation. The generated schema baseline is withheld."));
    }

    [Theory]
    [InlineData(", ForeignKey(\"fk_owner_badge\", ReferentialAction.Restrict)")]
    [InlineData(", OneToOneUnique(\"ux_owner_badge\")")]
    public void A_pair_without_both_constraint_marks_is_refused(string removed)
    {
        var source = Source(Owner(Navigation.Replace(removed, "") + Key), Badge(Inverse));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "MissingConstraintIntent"), OwnerRefused(source, "InvalidInverse"));
    }

    [Theory]
    [InlineData("[InverseOneToOne(\"Badge\")]", "[InverseOneToOne(\"Nothing\")]")]
    [InlineData("[InverseOneToOne(\"Badge\")]", "[InverseOneToOne(\"Badge\"), OneToOneUnique(\"ux_badge_owner\")]")]
    public void An_inverse_that_does_not_point_back_alone_is_refused_on_both_sides(string written, string changed)
    {
        var source = Source(Owner(Navigation + Key), Badge(Inverse.Replace(written, changed)));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "InvalidInverse"), OwnerRefused(source, "InvalidInverse"));
    }

    [Fact]
    public void An_inverse_that_points_at_another_type_is_refused_on_both_sides()
    {
        var source = Source(Owner(Navigation + Key),
            Badge("[InverseOneToOne(\"Badge\")] public Team? AccountOwner { get; set; } "),
            "[Table(\"team\")] public class Team { public Guid Id { get; set; } }");

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "InvalidInverse"),
            Refused(source, "Team? ", "AccountOwner", "StaffBadge", "InvalidInverse"));
    }

    [Fact]
    public void An_inverse_that_cannot_be_assigned_is_refused()
    {
        var source = Source(Owner(Navigation + Key), Badge(Inverse.Replace("set;", "init;")));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "InvalidNullability"), OwnerRefused(source, "InvalidInverse"));
    }

    [Fact]
    public void A_missing_inverse_property_is_refused()
    {
        var source = Source(Owner(Navigation + Key), Badge(""));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "InvalidInverse"));
    }

    private const string Unmanaged = "[Table(\"staff_badge\", Managed = false)] public class StaffBadge";

    private const string Mapped = "[Table(\"staff_badge\")] public class StaffBadge";

    private static string Unconstrained =>
        Navigation.Replace(", ForeignKey(\"fk_owner_badge\", ReferentialAction.Restrict)", "");

    [Fact]
    public void A_target_that_is_no_table_is_refused()
    {
        var source = Source(Owner(Unconstrained + Key),
            Badge(Inverse).Replace(Mapped, "public class StaffBadge"));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "UnsupportedSchema"));
    }

    [Fact]
    public void A_target_of_an_unmanaged_table_is_refused()
    {
        var source = Source(Owner(Unconstrained + Key), Badge(Inverse).Replace(Mapped, Unmanaged));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "UnsupportedSchema"), OwnerRefused(source, "InvalidInverse"));
    }

    [Theory]
    [InlineData("public Guid? Id { get; set; } ")]
    [InlineData("public Guid Number { get; set; } ")]
    public void An_owner_without_one_plain_key_is_refused(string id)
    {
        var source = Source(Owner(Navigation + Key, id: id), Badge(Inverse));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "UnsupportedKey"), OwnerRefused(source, "InvalidInverse"));
    }

    private static string ForeignKeyRefused(string source, string reason) => IndexRun.Error(
        IndexRun.At(source, "[OneToOne(\"BadgeId\", \"AccountOwner\"), OneToOneUnique(\"ux_owner_badge\"), ",
            "ForeignKey(\"fk_owner_badge\", ReferentialAction.Restrict)"),
        "ORMLITE035", "Foreign key on 'account_owner.Badge': " + reason + ". The generated schema baseline is withheld.");

    private static string NotLoaded(string source, string reason) => IndexRun.Error(
        IndexRun.At(source, "class ", "AccountOwner"), "ORMLITE026",
        "Navigation 'AccountOwner.Badge' cannot be loaded: " + reason + ". No LoadBadgeAsync is generated for it.");

    [Fact]
    public void A_nullable_target_key_is_refused_by_the_pair_and_by_its_constraint()
    {
        var source = Source(Owner(Navigation + Key), Badge(Inverse, "public Guid? Id { get; set; } "));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "UnsupportedKey"), OwnerRefused(source, "InvalidInverse"),
            ForeignKeyRefused(source, "UnsupportedKey"));
    }

    [Fact]
    public void A_keyless_target_is_refused_by_the_pair_the_loader_and_the_constraint()
    {
        var source = Source(Owner(Navigation + Key), Badge(Inverse, "public Guid Number { get; set; } "));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "UnsupportedKey"), OwnerRefused(source, "InvalidInverse"),
            NotLoaded(source, "'StaffBadge' has no key property, so there is no get by key to load it with"),
            ForeignKeyRefused(source, "UnsupportedKey"));
    }

    [Fact]
    public void A_json_target_key_is_refused_as_a_pair_key()
    {
        var source = Source(Owner(Navigation + Key),
            Badge(Inverse, "[Key, JsonColumn] public BadgeCode Id { get; set; } = new(); "),
            "public class BadgeCode { public int Number { get; set; } }");

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "UnsupportedKey"), OwnerRefused(source, "InvalidInverse"),
            NotLoaded(source,
                "its foreign key 'BadgeId' is System.Guid but the key 'Id' of 'StaffBadge' is Fixture.BadgeCode"),
            ForeignKeyRefused(source, "IncompatibleKey"));
    }

    [Fact]
    public void A_target_that_lost_a_second_key_is_refused_as_a_pair_key()
    {
        var source = Source(Owner(Navigation + Key),
            Badge(Inverse, "public Guid Id { get; set; } [Key] private Guid Code { get; set; } "));

        var run = IndexRun.Generate(source);

        Withholds(run,
            IndexRun.Error(
                IndexRun.At(source, "private Guid ", "Code"), "ORMLITE023",
                "Property 'StaffBadge.Code' cannot be handled by the generated code: it is a [Key] but it is declared "
                + "private and only public properties are mapped; the property is not mapped, and with a key lost no "
                + "keyed get, update or delete is generated for the entity. Make it public, or mark the property "
                + "[NotAColumn]"),
            BadgeRefused(source, "UnsupportedKey"), OwnerRefused(source, "InvalidInverse"),
            ForeignKeyRefused(source, "UnsupportedKey"));
    }

    [Fact]
    public void A_target_with_two_keys_is_refused_as_a_pair_key()
    {
        var source = Source(Owner(Navigation + Key),
            Badge(Inverse, "[Key] public Guid Id { get; set; } [Key] public Guid Code { get; set; } "));

        var run = IndexRun.Generate(source);

        Withholds(run,
            IndexRun.Error(
                IndexRun.At(source, "class ", "StaffBadge"), "ORMLITE022",
                ShapeReportTests.SeveralKeys("StaffBadge", "2", "Id, Code")),
            BadgeRefused(source, "UnsupportedKey"), OwnerRefused(source, "InvalidInverse"),
            IndexRun.Error(
                IndexRun.At(source, "class ", "StaffBadge"), "ORMLITE035",
                "Foreign key on 'staff_badge.<schema>': UnsupportedKey. The generated schema baseline is withheld."),
            ForeignKeyRefused(source, "UnsupportedKey"));
    }

    [Fact]
    public void A_foreign_key_that_is_no_column_is_refused()
    {
        var source = Source(Owner(Navigation + "public Guid? OtherId { get; set; } "), Badge(Inverse));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "UnmappedForeignKey"), OwnerRefused(source, "InvalidInverse"),
            NotLoaded(source, "its foreign key 'BadgeId' is not a mapped property of 'AccountOwner'. Add that property, "
                + "name the key property with [Reference(\"...\")] on the navigation, or mark the navigation "
                + "[NotAColumn]"),
            ForeignKeyRefused(source, "UnmappedColumn"));
    }

    [Fact]
    public void A_foreign_key_of_another_type_than_the_target_key_is_refused()
    {
        var source = Source(Owner(Navigation + "public long? BadgeId { get; set; } "), Badge(Inverse));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "IncompatibleKey"), OwnerRefused(source, "InvalidInverse"),
            NotLoaded(source, "its foreign key 'BadgeId' is long but the key 'Id' of 'StaffBadge' is System.Guid"),
            ForeignKeyRefused(source, "IncompatibleKey"));
    }

    private const string Spare = "[OneToOne(\"BadgeId\", \"AccountOwner\"), OneToOneUnique(\"ux_owner_spare\"), "
        + "ForeignKey(\"fk_owner_spare\", ReferentialAction.Restrict)] public SpareBadge? Spare { get; set; } ";

    private const string SpareType = "[Table(\"spare_badge\")] public class SpareBadge { public Guid Id { get; set; } "
        + "[InverseOneToOne(\"Spare\")] public AccountOwner? AccountOwner { get; set; } }\n";

    [Fact]
    public void Two_pairs_over_one_foreign_key_column_are_ambiguous()
    {
        var source = IndexRun.Usings + Owner(Navigation + Spare + Key) + SpareType + Badge(Inverse);

        var run = IndexRun.Generate(source);

        Withholds(run,
            Refused(source, "SpareBadge? ", "Spare", "AccountOwner", "AmbiguousPair"),
            IndexRun.Error(
                IndexRun.At(source, "Spare\")] public AccountOwner? ", "AccountOwner"), "ORMLITE036",
                "One-to-one navigation 'SpareBadge.AccountOwner': InvalidInverse. The generated schema baseline is "
                + "withheld."));
    }

    [Fact]
    public void Two_pairs_over_two_columns_are_both_described()
    {
        var run = IndexRun.Generate(IndexRun.Usings
            + Owner(Navigation + Spare.Replace("\"BadgeId\"", "\"SpareId\"") + Key
                + "public Guid? SpareId { get; set; } ")
            + Badge(Inverse) + SpareType);

        Accepts(run, Paired(), Paired()
            .Replace("\"BadgeId\", \"badge_id\"", "\"SpareId\", \"spare_id\"")
            .Replace("StaffBadge", "SpareBadge").Replace("\"Badge\"", "\"Spare\"")
            .Replace("fk_owner_badge", "fk_owner_spare").Replace("ux_owner_badge", "ux_owner_spare"));
    }

    private static string Second(string unique) => "[Table(\"second_owner\")] public class SecondOwner { "
        + "public Guid Id { get; set; } [OneToOne(\"BadgeId\", \"SecondOwner\"), OneToOneUnique(\"" + unique + "\"), "
        + "ForeignKey(\"fk_second_badge\", ReferentialAction.Restrict)] public SecondBadge? Badge { get; set; } "
        + "public Guid? BadgeId { get; set; } }\n"
        + "[Table(\"second_badge\")] public class SecondBadge { public Guid Id { get; set; } "
        + "[InverseOneToOne(\"Badge\")] public SecondOwner? SecondOwner { get; set; } }\n";

    [Fact]
    public void Two_owners_may_use_a_column_of_one_name()
    {
        var run = IndexRun.Generate(
            Source(Owner(Navigation + Key), Badge(Inverse), Second("ux_second_badge")));

        Accepts(run, Paired(), Paired()
            .Replace("global::Fixture.AccountOwner", "global::Fixture.SecondOwner")
            .Replace("global::Fixture.StaffBadge", "global::Fixture.SecondBadge")
            .Replace("\"AccountOwner\"", "\"SecondOwner\"")
            .Replace("fk_owner_badge", "fk_second_badge").Replace("ux_owner_badge", "ux_second_badge"));
    }

    [Theory]
    [InlineData("ux_owner_badge")]
    [InlineData("UX_OWNER_BADGE")]
    public void A_unique_name_used_twice_is_refused(string unique)
    {
        var source = Source(Owner(Navigation + Key), Badge(Inverse), Second(unique));

        var run = IndexRun.Generate(source);

        Withholds(run,
            IndexRun.Error(
                IndexRun.At(source, "public SecondBadge? ", "Badge"), "ORMLITE036",
                "One-to-one navigation 'SecondOwner.Badge': ConflictingConstraint. The generated schema baseline is "
                + "withheld."),
            IndexRun.Error(
                IndexRun.At(source, "public SecondOwner? ", "SecondOwner"), "ORMLITE036",
                "One-to-one navigation 'SecondBadge.SecondOwner': InvalidInverse. The generated schema baseline is "
                + "withheld."));
    }

    [Theory]
    [InlineData("[Index(\"Id\", Name = \"UX_OWNER_BADGE\")] ", "")]
    [InlineData("", "[ForeignKey(\"UX_OWNER_BADGE\", ReferentialAction.Cascade)] public Team? Team { get; set; } "
        + "public Guid TeamId { get; set; } ")]
    public void A_unique_name_taken_by_an_index_or_a_foreign_key_is_refused(string onClass, string members)
    {
        var source = Source(Owner(Navigation + Key + members, onClass), Badge(Inverse),
            "[Table(\"team\")] public class Team { public Guid Id { get; set; } }");

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "ConflictingConstraint"), OwnerRefused(source, "InvalidInverse"));
    }

    [Fact]
    public void A_blank_unique_name_is_refused()
    {
        var source = Source(Owner(Navigation.Replace("ux_owner_badge", "  ") + Key), Badge(Inverse));

        var run = IndexRun.Generate(source);

        Withholds(run, BadgeRefused(source, "ConflictingConstraint"), OwnerRefused(source, "InvalidInverse"));
    }

    [Fact]
    public void An_index_of_another_name_leaves_the_pair()
    {
        var run = IndexRun.Generate(
            Source(Owner(Navigation + Key, "[Index(\"Id\", Name = \"ix_owner_badge\")] "), Badge(Inverse)));

        Accepts(run, Paired());
    }

    private static IndexOutcome Limited(string source, string limit, string providers = "postgres")
    {
        var levels = string.Join("\n", Enum.GetValues<Capability>().Select(c => c + "=Native")) + "\n" + limit;
        return IndexRun.Generate(
            IndexRun.Compilation(source), [new ManifestText("/assets/ormlite.capabilities.postgres.txt", levels)],
            IndexRun.Options(("OrmLiteProviders", providers)));
    }

    private static string NoManifest(string provider) => IndexRun.Warning(
        IndexRun.Nowhere, "ORMLITE019",
        "Provider '" + provider + "' is named in OrmLiteProviders but no ormlite.capabilities." + provider
        + ".txt file was supplied as an additional file, so no declaration is checked against it");

    [Fact]
    public void A_provider_without_a_manifest_sets_no_limit()
    {
        var run = Limited(
            Source(Owner(Navigation.Replace("ux_owner_badge", "ux_owner_badge_limit2") + Key), Badge(Inverse)),
            "MaxIdentifierBytes=20", "sqlite");

        run.Reports(NoManifest("sqlite"));
        IndexRun.InOrder(
            [IndexRun.Flat(Paired(unique: "ux_owner_badge_limit2"))], run.Calls("OneToOne").Select(IndexRun.Flat));
    }

    [Fact]
    public void A_provider_without_a_manifest_does_not_lift_the_limit_of_another()
    {
        var source = Source(
            Owner(Navigation.Replace("ux_owner_badge", "ux_owner_badge_limit2") + Key), Badge(Inverse));

        var run = Limited(source, "MaxIdentifierBytes=20", "sqlite;postgres");

        Withholds(run,
            NoManifest("sqlite"),
            BadgeRefused(source, "ConflictingConstraint: identifier exceeds provider byte limit"),
            OwnerRefused(source, "InvalidInverse"));
    }

    [Theory]
    [InlineData("ux_owner_badge_limit", "MaxIdentifierBytes=20")]
    [InlineData("ux_owner_badge_éé", "MaxIdentifierBytes=20")]
    [InlineData("ux_owner_badge_much_too_long", "")]
    public void A_unique_name_within_the_provider_limit_is_accepted(string unique, string limit)
    {
        var run = Limited(
            Source(Owner(Navigation.Replace("ux_owner_badge", unique) + Key), Badge(Inverse)), limit);

        Accepts(run, Paired(unique: unique));
    }

    [Theory]
    [InlineData("ux_owner_badge_limit2")]
    [InlineData("ux_owner_badge_ééé")]
    public void A_unique_name_over_the_provider_limit_in_bytes_is_refused(string unique)
    {
        var source = Source(Owner(Navigation.Replace("ux_owner_badge", unique) + Key), Badge(Inverse));

        var run = Limited(source, "MaxIdentifierBytes=20");

        Withholds(run,
            BadgeRefused(source, "ConflictingConstraint: identifier exceeds provider byte limit"),
            OwnerRefused(source, "InvalidInverse"));
    }

    private sealed class ManifestText(string path, string text) : Microsoft.CodeAnalysis.AdditionalText
    {
        public override string Path => path;

        public override Microsoft.CodeAnalysis.Text.SourceText GetText(CancellationToken cancellationToken = default) =>
            Microsoft.CodeAnalysis.Text.SourceText.From(text, System.Text.Encoding.UTF8);
    }
}
