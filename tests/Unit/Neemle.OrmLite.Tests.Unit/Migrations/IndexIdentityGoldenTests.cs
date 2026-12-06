using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-353 (D3) and ORML-435 (F1): the identity of an index set names the reconcile migration, so it is pinned here on
// three fixtures whose hash was captured on origin/main 28f3cd51, BEFORE any change of the identity text. The plain set
// and the set with collated, lowered, descending, nulls and JSON-key terms but no filter keep their hash; the set with
// a filter has a new one (a typed, length-prefixed condition), which is pinned too. The version name of the reconcile
// has its format pinned.
public sealed class IndexIdentityGoldenTests
{
    private const string PlainHash = "52d4d85f92a8beef";

    private const string CollatedNoFilterHash = "0abd6ba5ed055de6";

    // The hash origin/main 28f3cd51 gave the same declarations: the text identity of a condition was ambiguous.
    private const string FilteredHashBefore = "6b4207eaab0eabe3";

    private const string FilteredHash = "ef68a4347e47bdf1";

    private static EntityDescriptor Members() =>
        EntityDescriptor.Of("Gold.Member", "members", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Email", "email", ColumnType.Text, false, false)
            .Property("Status", "status", ColumnType.Text, false, false)
            .Property("Rank", "rank", ColumnType.Int32, true, false)
            .Property("Active", "active", ColumnType.Bool, false, false)
            .Property("Doc", "doc", ColumnType.Json, true, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "member");

    private static EntityDescriptor Teams() =>
        EntityDescriptor.Of("Gold.Team", "teams", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Name", "name", ColumnType.Text, false, false);

    private static OrmSchema Plain() => OrmSchema.Of(
        "Gold",
        Members()
            .Index("ix_members_email", true, true, "email")
            .Index("ix_members_rank", false, false, "rank", "status"),
        Teams().Index("ix_teams_name", true, false, "name"));

    private static EntityDescriptor Collated() => Members()
        .Index("ix_members_email", true, true, "email")
        .Index(
            "ix_members_terms",
            false,
            false,
            IndexTerm.Asc("email").Collate("NOCASE").NullsFirst(),
            IndexTerm.LowerOf("status"),
            IndexTerm.Desc("rank").NullsLast(),
            IndexTerm.JsonKeyOf("doc", "k", JsonValueOrder.Number));

    private static OrmSchema CollatedNoFilter() =>
        OrmSchema.Of("Gold", Collated(), Teams().Index("ix_teams_name", true, false, "name"));

    private static OrmSchema Filtered() => OrmSchema.Of(
        "Gold",
        Collated().Filter(
            IndexCondition.Of("status", IndexFilterOp.Equal, "open"),
            IndexCondition.Of("rank", IndexFilterOp.GreaterOrEqual, 3L),
            IndexCondition.Of("active", IndexFilterOp.Equal, true),
            IndexCondition.NotNull("email"),
            IndexCondition.Null("doc")),
        Teams().Index("ix_teams_name", true, false, "name"));

    [Fact(DisplayName = "a set of plain indexes keeps the hash it had before the identity text changed")]
    public void A_plain_set_keeps_its_hash() => Assert.Equal(PlainHash, Plain().IndexSetHash);

    [Fact(DisplayName = "a set of collated, lowered, descending, nulls and JSON-key terms, no filter, keeps its hash")]
    public void A_set_of_terms_without_a_filter_keeps_its_hash() =>
        Assert.Equal(CollatedNoFilterHash, CollatedNoFilter().IndexSetHash);

    [Fact(DisplayName = "a set with a filter has the new typed identity, pinned")]
    public void A_set_with_a_filter_has_the_new_hash()
    {
        Assert.Equal(FilteredHash, Filtered().IndexSetHash);
        Assert.NotEqual(FilteredHashBefore, Filtered().IndexSetHash);
    }

    [Fact(DisplayName = "the reconcile version name is the prefix, the token and the index-set hash")]
    public void The_reconcile_version_name_has_its_format()
    {
        var schema = Filtered();
        var reconcile = schema.Contributions().Single(
            c => c.Version.StartsWith(OrmSchema.ReconcilePrefix, StringComparison.Ordinal));

        Assert.Equal("9900_orm_index_reconcile_Gold_" + FilteredHash, reconcile.Version);
        Assert.Equal(OrmSchema.ReconcilePrefix + "Gold_" + schema.IndexSetHash, reconcile.Version);
    }
}
