// Adapted from the section 803 reviewer repros of the ORML-442 / F2 pass (SqliteCatalog.ForeignKeysAsync attributed a
// foreign key name with OrdinalIgnoreCase, which folds é and É; SQLite folds ASCII case only).
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqliteTwinForeignKeyCatalogTests
{
    private static async Task<IReadOnlyList<string>> KeyNamesAsync(string setup, params string[] statements)
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path(setup) };
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await using var connection = new SqliteConnection("Data Source=" + files.Path(setup) + ";Pooling=False");
        await connection.OpenAsync();
        foreach (var statement in statements) await SqliteFiles.ExecAsync(connection, statement);

        var keys = await provider.CreateCatalog(connection).ForeignKeysAsync("c");

        return keys.Select(k => k.Name ?? "<null>").Order(StringComparer.Ordinal).ToList();
    }

    [Fact(DisplayName = "SQLite: keys over the twin columns é and É of one table keep their own names")]
    public async Task Keys_of_twin_columns_keep_their_names()
    {
        var names = await KeyNamesAsync(
            "columns.db",
            "CREATE TABLE p (id INTEGER PRIMARY KEY)",
            "CREATE TABLE c (id INTEGER PRIMARY KEY, \"é\" INTEGER, \"É\" INTEGER, "
            + "CONSTRAINT fk_lo FOREIGN KEY (\"é\") REFERENCES p (id), "
            + "CONSTRAINT fk_up FOREIGN KEY (\"É\") REFERENCES p (id))");

        Assert.Equal(["fk_lo", "fk_up"], names);
    }

    [Fact(DisplayName = "SQLite: two keys over one column to the twin parents é and É keep their own names")]
    public async Task Keys_to_twin_parents_keep_their_names()
    {
        var names = await KeyNamesAsync(
            "parents.db",
            "CREATE TABLE \"é\" (id INTEGER PRIMARY KEY)",
            "CREATE TABLE \"É\" (id INTEGER PRIMARY KEY)",
            "CREATE TABLE c (id INTEGER PRIMARY KEY, a INTEGER, "
            + "CONSTRAINT fk_lo FOREIGN KEY (a) REFERENCES \"é\" (id) ON DELETE CASCADE, "
            + "CONSTRAINT fk_up FOREIGN KEY (a) REFERENCES \"É\" (id))");

        Assert.Equal(["fk_lo", "fk_up"], names);
    }

    [Fact(DisplayName = "SQLite: a key is still named when its table, parent and columns differ only by ASCII case")]
    public async Task Keys_match_by_ascii_case()
    {
        var names = await KeyNamesAsync(
            "ascii.db",
            "CREATE TABLE P (Id INTEGER PRIMARY KEY)",
            "CREATE TABLE c (id INTEGER PRIMARY KEY, A INTEGER, CONSTRAINT fk_a FOREIGN KEY (a) REFERENCES p (id))");

        Assert.Equal(["fk_a"], names);
    }
}
