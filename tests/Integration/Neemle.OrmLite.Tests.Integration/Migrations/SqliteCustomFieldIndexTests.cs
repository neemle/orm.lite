using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-312 on real SQLite: the custom field indexes are created by a run, listed, used by the ORML-311 marker read, enforce
// uniqueness and are dropped by the derived Down; an instant field is indexed and used; a reconcile of a term creates, keeps
// and replaces it.
public sealed class SqliteCustomFieldIndexTests
{
    private static (SqliteFiles Files, System.Data.Common.DbDataSource Source, ISqlProvider Provider) Open(string name)
    {
        var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path(name) };
        return (files, SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(options));
    }

    [Fact(DisplayName = "ORML-312 AC2 custom field indexes are created, listed, used by the marker read, unique where asked, and dropped by the derived Down on SQLite, an instant included")]
    public async Task Custom_field_indexes_on_sqlite()
    {
        var (files, source, provider) = Open("cfindex.db");
        using var _ = files;

        await new CustomFieldIndexScenario(source, provider, sqlite: true).RunAsync();
    }

    [Fact(DisplayName = "ORML-312 AC2 a reconcile of a custom field term creates it, keeps it, and replaces it when the field or the read kind changes on SQLite")]
    public async Task Reconcile_custom_field_on_sqlite()
    {
        var (files, source, provider) = Open("cfreconcile.db");
        using var _ = files;

        await new CustomFieldIndexScenario(source, provider, sqlite: true).ReconcileAsync();
    }
}
