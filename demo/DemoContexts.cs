using Neemle.OrmLite;
using Npgsql;

namespace OrmLiteDemo;

internal static class DemoContexts
{
    internal static Task<OrmContext> OpenBesideAsync(OrmContext db, string? provider = null)
    {
        var text = db.DataSource.ConnectionString;
        if (db.Provider.Id == "postgres")
        {
            var name = new NpgsqlConnectionStringBuilder(text).Database;
            var server = Environment.GetEnvironmentVariable("ORMLITE_GRAPH_POSTGRES");
            text = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        }

        return OrmLite.OpenAsync(new OrmLiteOptions { Provider = provider ?? db.Provider.Id, ConnectionString = text });
    }
}
