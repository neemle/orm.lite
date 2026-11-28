#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Threading.Tasks;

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
        var subscribers = OrmSubscribers.Of<T>(db);
        await OrmSubscribers.RunAsync(subscribers, s => s.BeforeInsertAsync(e));
        var row = values(e);
        await WriteAsync(db, conn, c => RunAsync(Command(c, Compile(db, EntityStatements.Insert(d, row), StatementKind.Write, d.Table)),
            async cmd =>
            {
                if (!d.KeyGenerated) return await cmd.RunNonQueryAsync(StatementKind.Write);
                setKey!(e, Convert.ToInt64(await cmd.RunScalarAsync(StatementKind.Write), CultureInfo.InvariantCulture));
                return 1;
            }));
        if (d.Version is not null) setVersion!(e, 1);
        await OrmSubscribers.RunAsync(subscribers, s => s.AfterInsertAsync(e));
    }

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
        var subscribers = OrmSubscribers.Of<T>(db);
        await OrmSubscribers.RunAsync(subscribers, s => s.BeforeUpdateAsync(e));
        var row = values(e);
        var rows = await WriteAsync(db, conn, c => RunAsync(
            Command(c, Compile(db, EntityStatements.Update(d, row), StatementKind.Write, d.Table)),
            cmd => cmd.RunNonQueryAsync(StatementKind.Write)));
        if (d.Version is { } version)
        {
            if (rows == 0) throw new OptimisticConcurrencyException(d.ClrType);
            setVersion!(e, Convert.ToInt64(row[IndexOf(d, version)], CultureInfo.InvariantCulture) + 1);
        }
        await OrmSubscribers.RunAsync(subscribers, s => s.AfterUpdateAsync(e));
        return rows;
    }

    /// <summary>
    /// The generated delete by the complete key: returns the affected row count; a versioned entity also matches
    /// <paramref name="version"/> and throws when no row matched.
    /// </summary>
    public static Task<int> DeleteEntityAsync<T>(OrmContext db, EntityDescriptor d, object?[] key, object? version = null)
        where T : class =>
        DeleteEntityCoreAsync<T>(db, null, d, key, version);

    public static Task<int> DeleteEntityAsync<T>(OrmContext db, DbConnection conn, EntityDescriptor d, object?[] key,
        object? version = null) where T : class
    {
        ArgumentNullException.ThrowIfNull(conn);
        return DeleteEntityCoreAsync<T>(db, conn, d, key, version);
    }

    private static async Task<int> DeleteEntityCoreAsync<T>(OrmContext db, DbConnection? conn, EntityDescriptor d,
        object?[] key, object? version) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        var subscribers = OrmSubscribers.Of<T>(db);
        await OrmSubscribers.RunAsync(subscribers, s => s.BeforeDeleteAsync(key));
        var rows = await WriteAsync(db, conn, c => RunAsync(
            Command(c, Compile(db, EntityStatements.DeleteByKey(d, key, version), StatementKind.Write, d.Table)),
            cmd => cmd.RunNonQueryAsync(StatementKind.Write)));
        if (d.Version is not null && rows == 0) throw new OptimisticConcurrencyException(d.ClrType);
        await OrmSubscribers.RunAsync(subscribers, s => s.AfterDeleteAsync(key));
        return rows;
    }

    /// <summary>ORML-119: the get by the complete key; null when no row matches.</summary>
    public static async Task<T?> GetByKeyAsync<T>(OrmContext db, EntityDescriptor d, object?[] key,
        Func<DbDataReader, T> map) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        await using var conn = await db.DataSource.OpenConnectionAsync();
        return await GetByKeyAsync(db, conn, d, key, map);
    }

    public static async Task<T?> GetByKeyAsync<T>(OrmContext db, DbConnection conn, EntityDescriptor d, object?[] key,
        Func<DbDataReader, T> map) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(map);
        await using var cmd = Command(conn, Compile(db, EntityStatements.GetByKey(d, key), StatementKind.Read, d.Table));
        await using var r = await cmd.RunReaderAsync(StatementKind.Read);
        return await r.ReadAsync() ? map(r) : null;
    }

    // The owned form takes the provider's write gate and its own connection; the borrowed form takes the gate unless a
    // unit of work already holds the connection, exactly like the row forms.
    private static async Task<int> WriteAsync(OrmContext db, DbConnection? conn, Func<DbConnection, Task<int>> write)
    {
        if (conn is not null) return await BorrowedWriteAsync(db, conn, write);
        await using var writer = await db.Provider.EnterWriteAsync(db.DataSource);
        await using var owned = await db.DataSource.OpenConnectionAsync();
        return await write(owned);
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
