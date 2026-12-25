using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Ports;

// The migration identity is computed by the core from the declarations alone. This project loads no shipped provider,
// so the values pinned here are the values of a process without PostgreSQL or SQLite; the same literals are pinned in
// tests/Tests/Nodes/MigrationIdentityUpgradeTests.cs, where both providers are loaded.
public sealed class MigrationIdentityTests
{
    private const string IndexSetHashOfDocs = "b590ddf4256c5bca";

    private static EntityDescriptor Doc() =>
        EntityDescriptor.Of("global::T.Doc", "docs", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .Index("ix_docs_name", true, true, "name")
            .SoftDelete("DeletedAt", "deleted_at", "doc");

    [Fact(DisplayName = "no shipped provider is registered in this project, so the identity below is the one of a "
        + "process that loaded neither PostgreSQL nor SQLite")]
    public void No_shipped_provider_is_registered()
    {
        Assert.Null(ProviderRegistry.Find("postgres"));
        Assert.Null(ProviderRegistry.Find("sqlite"));
    }

    [Fact(DisplayName = "the index-set identity and the reconcile version name are computed from the declarations "
        + "alone, with no provider registered")]
    public void The_index_set_identity_needs_no_provider()
    {
        var schema = OrmSchema.Of("Tok", Doc());

        Assert.Equal(IndexSetHashOfDocs, schema.IndexSetHash);
        var reconcile = schema.Contributions().Single(
            c => c.Version.StartsWith(OrmSchema.ReconcilePrefix, StringComparison.Ordinal));
        Assert.Equal(OrmSchema.ReconcilePrefix + "Tok_" + IndexSetHashOfDocs, reconcile.Version);
    }
}
