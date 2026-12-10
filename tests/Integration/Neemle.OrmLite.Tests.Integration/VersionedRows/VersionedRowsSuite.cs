using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.VersionedRows;

public sealed record VerNote(long Id, string Name, DateTime? DeletedAt);

public abstract class VersionedRowsSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private static readonly EntityDescriptor Descriptor = EntityDescriptor.Of(typeof(VerNote).FullName!, "ver_notes", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Name", "name", ColumnType.Text, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "ver_note")
        .History(RowHistoryMode.Orm);

    private OrmContext Db => database.Context;

    private Query<VerNote> Notes() => new(Db, r => new(
        Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))), r.GetString(r.GetOrdinal("name")),
        r.IsDBNull(r.GetOrdinal("deleted_at")) ? null : DateTime.UtcNow));

    private async Task CreateAsync()
    {
        OrmMeta.Register<VerNote>(Descriptor);
        await database.ExecuteAsync("DROP TABLE IF EXISTS ver_notes");
        foreach (var node in EntityStatements.CreateTables(Descriptor))
            await database.ExecuteAsync(StatementCompiler.Compile(node, Db.Provider, StatementKind.Ddl).Text);
        await database.ExecuteAsync("INSERT INTO ver_notes (id, name) VALUES (1, 'a'), (2, 'x')");
    }

    private async Task<long> CountAsync(string where)
    {
        await using var connection = await Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM ver_notes WHERE " + where;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    [SkippableFact]
    public async Task A_write_flips_the_old_version_and_inserts_the_new_one_and_reads_see_the_current_row()
    {
        database.RequireAvailable();
        await CreateAsync();

        var changed = await Notes().Where(n => n.Id == 1).Set(n => n.Name, "b").UpdateAsync();

        Assert.Equal(1, changed);
        Assert.Equal(2, await CountAsync("id = 1"));
        Assert.Equal(1, await CountAsync("id = 1 AND _cur = 1 AND _ver = 2 AND name = 'b'"));
        Assert.Equal(1, await CountAsync("id = 1 AND _cur IS NULL AND _ver = 1 AND name = 'a'"));
        Assert.Equal(["b"], (await Notes().Where(n => n.Id == 1).ToListAsync()).Select(n => n.Name));
        Assert.Equal(["a", "b"], (await Notes().Where(n => n.Id == 1).IncludingVersions().OrderBy(n => n.Name).ToListAsync())
            .Select(n => n.Name));
        Assert.Equal(["x"], (await Notes().Where(n => n.Id == 2).ToListAsync()).Select(n => n.Name));
    }

    [SkippableFact]
    public async Task A_soft_delete_is_a_new_version_and_a_purge_removes_every_version_of_the_key()
    {
        database.RequireAvailable();
        await CreateAsync();
        await Notes().Where(n => n.Id == 1).Set(n => n.Name, "b").UpdateAsync();

        Assert.Equal(1, await Notes().Where(n => n.Id == 1).DeleteAsync());

        Assert.Equal(3, await CountAsync("id = 1"));
        Assert.Empty(await Notes().Where(n => n.Id == 1).ToListAsync());
        Assert.Single(await Notes().Where(n => n.Id == 1).IncludingDeleted().ToListAsync());
        Assert.Equal(3, (await Notes().Where(n => n.Id == 1).IncludingDeleted().IncludingVersions().ToListAsync()).Count);

        Assert.Equal(1, await Notes().Where(n => n.Id == 1).PurgeAsync());
        Assert.Equal(0, await CountAsync("id = 1"));
        Assert.Equal(1, await CountAsync("id = 2"));
    }

    [SkippableFact]
    public async Task The_database_refuses_a_second_current_version_of_one_key()
    {
        database.RequireAvailable();
        await CreateAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => database.ExecuteAsync("INSERT INTO ver_notes (id, name, _ver) VALUES (1, 'dup', 2)"));
    }

    [SkippableFact]
    public async Task A_write_that_matches_nothing_writes_nothing()
    {
        database.RequireAvailable();
        await CreateAsync();

        Assert.Equal(0, await Notes().Where(n => n.Id == 99).Set(n => n.Name, "z").UpdateAsync());
        Assert.Equal(2, await CountAsync("1 = 1"));
    }
}

public sealed class SqliteVersionedRowsTests(SqliteDatabase database)
    : VersionedRowsSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresVersionedRowsTests(PostgresDatabase database)
    : VersionedRowsSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
