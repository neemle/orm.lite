using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

internal static class PostgresOnlineIndex
{
    internal static async Task<OnlinePlan> PlanAsync(
        ISqlProvider provider, DbConnection connection, CreateIndex index, CancellationToken ct)
    {
        var state = await ReadAsync(connection, index, ct);
        if (state is { TableKind: PostgresDdlDataLiterals.PartitionedTableKind })
            throw new ArgumentException(
                $"The index '{index.Index}' cannot be built concurrently: table '{index.Table}' is partitioned. "
                + "Create it without Concurrently.");
        if (state is not { Taken: true } held) return new OnlinePlan(DdlCompiler.Compile(index, provider));
        Require(index, held);
        return new OnlinePlan([]);
    }

    internal static async Task VerifyAsync(DbConnection connection, CreateIndex index, CancellationToken ct)
    {
        if (await ReadAsync(connection, index, ct) is not { Taken: true } held)
            throw new ArgumentException(
                $"The index '{index.Index}' on table '{index.Table}' does not exist after its build. "
                + "Run the migration again.");
        Require(index, held);
    }

    private static void Require(
        CreateIndex index, (string TableKind, bool Taken, bool Valid, string? Owner, bool SameTable) held)
    {
        if (held.Owner is null)
            throw new ArgumentException(
                $"The index '{index.Index}' on table '{index.Table}' cannot be built: a relation that is not an index "
                + "has that name. Rename the index or that relation.");
        if (!held.SameTable)
            throw new ArgumentException(
                $"The index '{index.Index}' on table '{index.Table}' cannot be built: an index of that name is on "
                + $"table '{held.Owner}'. Rename this index or drop that one.");
        if (!held.Valid)
            throw new ArgumentException(
                $"The index '{index.Index}' on table '{index.Table}' is not valid: an earlier build failed or another "
                + $"build is still running. When none runs, drop it (DROP INDEX CONCURRENTLY \"{index.Index}\"), "
                + "remove the cause and run the migration again.");
    }

    private static async Task<(string TableKind, bool Taken, bool Valid, string? Owner, bool SameTable)?> ReadAsync(
        DbConnection connection, CreateIndex index, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = PostgresDdlDataLiterals.OnlineIndexState;
        command.AddParam(PostgresDdlDataLiterals.OnlineIndexParameter, index.Index);
        command.AddParam(PostgresDdlDataLiterals.OnlineTableParameter, index.Table);
        await using var reader = await command.RunReaderAsync(StatementKind.Read, ct);
        if (!await reader.ReadAsync(ct)) return null;
        return (
            reader.GetString(0),
            reader.GetBoolean(1),
            !reader.IsDBNull(2) && reader.GetBoolean(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            !reader.IsDBNull(4) && reader.GetBoolean(4));
    }
}
