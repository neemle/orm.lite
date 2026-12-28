using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.JsonbColumns;

public sealed class SqliteJsonbValueTests
{
    [Fact]
    public async Task A_document_written_through_the_ORM_bind_reads_back_through_FromStorage()
    {
        const string document = "{\"tab\":\"details\",\"order\":3,\"labels\":[\"a\",\"b\"]}";

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using (var create = connection.CreateCommand())
        {
            create.CommandText = "CREATE TABLE fixture_docs (id TEXT PRIMARY KEY, payload TEXT)";
            await create.ExecuteNonQueryAsync();
        }

        var written = Jsonb.Parse(document);

        await using (var insert = connection.CreateCommand())
        {
            insert.CommandText = "INSERT INTO fixture_docs (id, payload) VALUES (@p0, @p1)";
            DbExtensions.AddParam(insert, "p0", "row-1");
            DbExtensions.AddParam(insert, "p1", (object?)written?.Json ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync();
        }

        await using var read = connection.CreateCommand();
        read.CommandText = "SELECT payload FROM fixture_docs WHERE id = @k";
        DbExtensions.AddParam(read, "k", "row-1");

        await using var reader = await read.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        var roundTripped = Jsonb.FromStorage(reader.GetString(0));

        Assert.Equal(written, roundTripped);
        Assert.Equal(document, roundTripped.Json);
    }

    [Fact]
    public async Task A_Jsonb_handed_to_AddParam_unwrapped_binds_as_its_document_text()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        var parameter = DbExtensions.AddParam(cmd, "p0", Jsonb.Parse("{\"a\":1}"));

        Assert.Equal("{\"a\":1}", parameter.Value);
        Assert.IsType<string>(parameter.Value);
    }

    [Fact]
    public async Task A_null_document_binds_as_DBNull_rather_than_throwing_inside_the_ORM()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using (var create = connection.CreateCommand())
        {
            create.CommandText = "CREATE TABLE fixture_docs (id TEXT PRIMARY KEY, payload TEXT)";
            await create.ExecuteNonQueryAsync();
        }

        Jsonb? absent = null;

        await using (var insert = connection.CreateCommand())
        {
            insert.CommandText = "INSERT INTO fixture_docs (id, payload) VALUES (@p0, @p1)";
            DbExtensions.AddParam(insert, "p0", "row-1");
            DbExtensions.AddParam(insert, "p1", (object?)absent?.Json ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync();
        }

        await using var read = connection.CreateCommand();
        read.CommandText = "SELECT payload FROM fixture_docs WHERE id = @k";
        DbExtensions.AddParam(read, "k", "row-1");

        await using var reader = await read.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.True(await reader.IsDBNullAsync(0));
    }
}
