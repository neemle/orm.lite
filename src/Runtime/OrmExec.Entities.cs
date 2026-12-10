#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Threading.Tasks;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// The entity forms of the generated insert, update, get and delete (ORML-119/120/121/127): each runs the subscribers of
/// the entity type around the statement, takes the complete key, fills a database-generated key and keeps the row
/// version. The generated repositories call these; the row forms above remain for code that already uses them.
/// </summary>
public static partial class OrmExec
{
    public static Task InsertEntityAsync<T>(OrmContext db, EntityDescriptor d, T e, Func<T, object?[]> values,
        Action<T, long>? setKey = null, Action<T, long>? setVersion = null) where T : class =>
        InsertEntityCoreAsync(db, null, d, e, values, setKey, setVersion);

    public static Task InsertEntityAsync<T>(OrmContext db, DbConnection conn, EntityDescriptor d, T e,
        Func<T, object?[]> values, Action<T, long>? setKey = null, Action<T, long>? setVersion = null) where T : class
    {
        ArgumentNullException.ThrowIfNull(conn);
        return InsertEntityCoreAsync(db, conn, d, e, values, setKey, setVersion);
    }

    private static async Task InsertEntityCoreAsync<T>(OrmContext db, DbConnection? conn, EntityDescriptor d, T e,
        Func<T, object?[]> values, Action<T, long>? setKey, Action<T, long>? setVersion) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        db.RequirePrimary("a write");
        var assignKey = Setter(d.KeyGenerated, setKey, nameof(setKey));
        var assignVersion = Setter(d.Version is not null, setVersion, nameof(setVersion));
        var subscribers = OrmSubscribers.Of<T>(db);
        await OrmSubscribers.RunAsync(subscribers, s => s.BeforeInsertAsync(e));
        var row = values(e);
        await WriteAsync(db, conn, c => RunAsync(Command(c, Compile(db, EntityStatements.Insert(d, row), StatementKind.Write, d.Table)),
            async cmd =>
            {
                if (!d.KeyGenerated) return await cmd.RunNonQueryAsync(StatementKind.Write);
                // No returned row means the database inserted none (a trigger may suppress it): never a key of 0.
                var key = await cmd.RunScalarAsync(StatementKind.Write)
                    ?? throw new InvalidOperationException(d.ClrType + ": the insert returned no key, so the database "
                        + "inserted no row.");
                assignKey!(e, Convert.ToInt64(key, CultureInfo.InvariantCulture));
                return 1;
            }));
        assignVersion?.Invoke(e, 1);
        await OrmSubscribers.RunAsync(subscribers, s => s.AfterInsertAsync(e));
    }

    // A write shape that produces a key or a version needs the setter that hands it back; it is refused before any hook
    // or SQL rather than after the row is written.
    private static Action<T, long>? Setter<T>(bool needed, Action<T, long>? setter, string name) =>
        needed && setter is null
            ? throw new ArgumentNullException(name, "this descriptor's write hands back a value and needs " + name + ".")
            : setter;

    /// <summary>The generated update: returns the affected row count; a versioned entity that matched no row throws.</summary>
    public static Task<int> UpdateEntityAsync<T>(OrmContext db, EntityDescriptor d, T e, Func<T, object?[]> values,
        Action<T, long>? setVersion = null) where T : class =>
        UpdateEntityCoreAsync(db, null, d, e, values, setVersion);

    public static Task<int> UpdateEntityAsync<T>(OrmContext db, DbConnection conn, EntityDescriptor d, T e,
        Func<T, object?[]> values, Action<T, long>? setVersion = null) where T : class
    {
        ArgumentNullException.ThrowIfNull(conn);
        return UpdateEntityCoreAsync(db, conn, d, e, values, setVersion);
    }

    private static async Task<int> UpdateEntityCoreAsync<T>(OrmContext db, DbConnection? conn, EntityDescriptor d, T e,
        Func<T, object?[]> values, Action<T, long>? setVersion) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        db.RequirePrimary("a write");
        var assignVersion = Setter(d.Version is not null, setVersion, nameof(setVersion));
        var subscribers = OrmSubscribers.Of<T>(db);
        await OrmSubscribers.RunAsync(subscribers, s => s.BeforeUpdateAsync(e));
        var row = values(e);
        var statement = CompileEntity(db, d, EntityStatements.Update(d, row));
        var rows = await RunEntityWriteAsync(db, conn, statement);
        if (d.Version is { } version)
        {
            Matched(d, rows);
            assignVersion!(e, Convert.ToInt64(row[IndexOf(d, version)], CultureInfo.InvariantCulture) + 1);
        }
        await OrmSubscribers.RunAsync(subscribers, s => s.AfterUpdateAsync(e));
        return rows;
    }

    // ORML-121: a versioned write that matched no row was outdated; it changed nothing and says so.
    private static void Matched(EntityDescriptor d, int rows)
    {
        if (rows == 0) throw new OptimisticConcurrencyException(d.ClrType);
    }

    /// <summary>
    /// The delete by the complete key (ORML-119): returns the affected row count; a versioned entity also matches
    /// <paramref name="version"/> and throws when no row matched (ORML-121). The generated DeleteAsync runs the delete
    /// hooks of the entity around this call (ORML-127).
    /// </summary>
    public static Task<int> DeleteEntityAsync(OrmContext db, EntityDescriptor d, object?[] key, object? version = null) =>
        DeleteEntityCoreAsync(db, null, d, key, version);

    public static Task<int> DeleteEntityAsync(OrmContext db, DbConnection conn, EntityDescriptor d, object?[] key,
        object? version = null)
    {
        ArgumentNullException.ThrowIfNull(conn);
        return DeleteEntityCoreAsync(db, conn, d, key, version);
    }

    private static async Task<int> DeleteEntityCoreAsync(OrmContext db, DbConnection? conn, EntityDescriptor d,
        object?[] key, object? version)
    {
        ArgumentNullException.ThrowIfNull(db);
        db.RequirePrimary("a write");
        var statement = CompileEntity(db, d, EntityStatements.DeleteByKey(d, key, version));
        var rows = await RunEntityWriteAsync(db, conn, statement);
        if (d.Version is not null) Matched(d, rows);
        return rows;
    }

    /// <summary>ORML-119: the get by the complete key; null when no row matches.</summary>
    public static async Task<T?> GetByKeyAsync<T>(OrmContext db, EntityDescriptor d, object?[] key,
        Func<DbDataReader, T> map) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        T? found = null;
        await OwnedAsync(db, async conn => found = await GetByKeyAsync(db, conn, d, key, map));
        return found;
    }

    public static async Task<T?> GetByKeyAsync<T>(OrmContext db, DbConnection conn, EntityDescriptor d, object?[] key,
        Func<DbDataReader, T> map) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(map);
        T? found = null;
        await ReadAsync(Command(conn, Compile(db, EntityStatements.GetByKey(d, key), StatementKind.Read, d.Table)),
            async r =>
            {
                if (await r.ReadAsync()) found = map(r);
            });
        return found;
    }

    // Opens a connection of its own for one read and always disposes it.
    private static async Task OwnedAsync(OrmContext db, Func<DbConnection, Task> use)
    {
        var conn = await db.DataSource.OpenConnectionAsync();
        try
        {
            await use(conn);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    // Runs one reading command and always disposes the reader and the command.
    private static async Task ReadAsync(DbCommand cmd, Func<DbDataReader, Task> read)
    {
        try
        {
            var r = await cmd.RunReaderAsync(StatementKind.Read);
            try
            {
                await read(r);
            }
            finally
            {
                await r.DisposeAsync();
            }
        }
        finally
        {
            await cmd.DisposeAsync();
        }
    }

    // The owned form takes the provider's write gate and its own connection; the borrowed form takes the gate unless a
    // unit of work already holds the connection, exactly like the row forms.
    private static async Task<int> WriteAsync(OrmContext db, DbConnection? conn, Func<DbConnection, Task<int>> write)
    {
        if (conn is not null) return await BorrowedWriteAsync(db, conn, write);
        await GateCheck.WaitAsync(db.DataSource);
        await using var writer = await db.Provider.EnterWriteAsync(db.DataSource);
        await using var owned = await db.DataSource.OpenConnectionAsync();
        return await write(owned);
    }

    private static Statement CompileEntity(OrmContext db, EntityDescriptor d, Node tree)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (!VersionedWrite.Versioned(d.Soft) || tree is not Update update) return Compile(db, tree, StatementKind.Write, d.Table);
        return VersionedWrite.Plan(db.Provider, d.Table, d.KeyColumns.Select(k => k.Column).ToList(),
            d.Columns.Select(c => c.Column).ToList(), update, VersionedWrite.NextOrdinal(update), QueryScope.None);
    }

    private static async Task VersionedUpdateAsync(OrmContext db, DbConnection? conn, EntityDescriptor d, object?[] values)
    {
        var rows = await RunEntityWriteAsync(db, conn, CompileEntity(db, d, EntityStatements.Update(d, values)));
        if (d.Version is not null) Matched(d, rows);
    }

    private static Task<int> VersionedDeleteAsync(OrmContext db, DbConnection? conn, EntityDescriptor d, object? key)
    {
        if (d.Version is not null)
            throw new InvalidOperationException(d.ClrType + " carries a row version: delete it by its key and version with "
                + "OrmExec.DeleteEntityAsync (the generated DeleteAsync does), so a row changed since it was read stays.");
        return RunEntityWriteAsync(db, conn, CompileEntity(db, d, EntityStatements.Delete(d, key)));
    }

    private static async Task<int> RunEntityWriteAsync(OrmContext db, DbConnection? conn, Statement statement)
    {
        if (statement.Versioned is not { } plan) return await WriteAsync(db, conn, c => RunAsync(Command(c, statement), cmd => cmd.RunNonQueryAsync(StatementKind.Write)));
        ArgumentNullException.ThrowIfNull(db);
        db.RequirePrimary("a write");
        var unit = conn is null ? null : UnitOfWork.TransactionOn(conn);
        return await VersionedRunner.RunAsync(db.Provider, db.DataSource, conn, unit, unit is not null, plan);
    }

    // Runs one command and always disposes it.
    private static async Task<int> RunAsync(DbCommand cmd, Func<DbCommand, Task<int>> run)
    {
        try
        {
            return await run(cmd);
        }
        finally
        {
            await cmd.DisposeAsync();
        }
    }

    private static async Task<int> BorrowedWriteAsync(OrmContext db, DbConnection conn, Func<DbConnection, Task<int>> write)
    {
        await using var gate = await GateAsync(db, conn);
        return await write(conn);
    }

    private static int IndexOf(EntityDescriptor d, ColumnDescriptor column)
    {
        for (var i = 0; ; i++)
            if (ReferenceEquals(d.Columns[i], column)) return i;
    }
}
