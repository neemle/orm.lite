using System.Data;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class ConnectionDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var provider = args.FirstOrDefault() ?? "sqlite";
        var ok = provider == "postgres" ? await PostgresAsync() : await SqliteAsync(provider);
        Console.WriteLine(ok ? "connections chapter ok; scratch removed" : "connections chapter FAILED");
        Console.WriteLine($"25. isolation and replica reads: {(ok ? "ok" : "FAILED")}");
        return ok ? 0 : 1;
    }

    internal static async Task<bool> CheckIsolationAsync(OrmContext db)
    {
        bool serializable;
        await using (var work = await UnitOfWork.BeginAsync(db, IsolationLevel.Serializable))
        {
            serializable = work.Transaction.IsolationLevel == IsolationLevel.Serializable;
            if (db.Provider.Id == "postgres")
            {
                await using var command = work.Connection.CreateCommand();
                command.Transaction = work.Transaction;
                command.CommandText = "SHOW transaction_isolation";
                serializable &= await command.ExecuteScalarAsync() is "serializable";
            }
            var row = Account("isolation");
            var inserted = new Row<LedgerAccount>().With(account => account.Id, row.Id)
                .With(account => account.Owner, row.Owner).With(account => account.Balance, row.Balance);
            await LedgerAccountOrm.Query(db).On(work).InsertManyAsync([inserted]);
            var received = await LedgerAccountOrm.Query(db).On(work).Where(account => account.Id == row.Id)
                .FirstOrDefaultAsync();
            serializable &= received?.Owner == row.Owner;
        }
        var snapshotRefused = await RejectSnapshotAsync(db);
        Console.WriteLine($"isolation: serializable {serializable}; snapshot refused {snapshotRefused}");
        return serializable && snapshotRefused;
    }

    private static async Task<bool> RejectSnapshotAsync(OrmContext db)
    {
        try
        {
            await using var work = await UnitOfWork.BeginAsync(db, IsolationLevel.Snapshot);
            return false;
        }
        catch (CapabilityNotSupportedException error) when (error.Capability == Capability.TransactionIsolation)
        {
            return true;
        }
    }

    private static async Task<bool> PostgresAsync()
    {
        var replica = await GraphDemoDatabase.OpenAsync("postgres");
        bool ok;
        await using (replica)
        {
            await replica.Context.MigrateAsync();
            await using var replicaSource = replica.CreatePostgresDataSource();
            var primary = await GraphDemoDatabase.OpenAsync("postgres", replicaSource);
            await using (primary)
            {
                var db = primary.Context;
                await db.MigrateAsync();
                var row = Account("on primary");
                await LedgerAccountOrm.InsertAsync(db, row);
                var replicaRow = new LedgerAccount { Id = row.Id, Owner = "on replica" };
                await LedgerAccountOrm.InsertAsync(replica.Context, replicaRow);
                var reads = db.ForReads();
                var direct = await LedgerAccountOrm.GetAsync(db, row.Id);
                var routed = await LedgerAccountOrm.GetAsync(reads, row.Id);
                var refused = await RejectReplicaUnitAsync(reads);
                var distinct = direct?.Owner == "on primary" && routed?.Owner == "on replica";
                Console.WriteLine($"replica (PostgreSQL): distinct rows {distinct}; unit refused {refused}");
                ok = await CheckIsolationAsync(db) && distinct && refused;
            }
            ok &= primary.CleanupSucceeded;
        }
        return ok && replica.CleanupSucceeded;
    }

    private static async Task<bool> RejectReplicaUnitAsync(OrmContext reads)
    {
        try
        {
            await using var work = await UnitOfWork.BeginAsync(reads);
            return false;
        }
        catch (InvalidOperationException error) when (error.Message.Contains("ForReads()", StringComparison.Ordinal))
        {
            return true;
        }
    }

    private static async Task<bool> SqliteAsync(string provider)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(provider);
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            var row = Account("on SQLite");
            await LedgerAccountOrm.InsertAsync(db, row);
            var refused = await RejectSqliteReplicaAsync(db);
            var normal = (await LedgerAccountOrm.GetAsync(db, row.Id))?.Owner == row.Owner;
            Console.WriteLine($"replica (SQLite): configuration refused {refused}; normal read {normal}");
            ok = await CheckIsolationAsync(db) && refused && normal;
        }
        return ok && scratch.CleanupSucceeded;
    }

    private static async Task<bool> RejectSqliteReplicaAsync(OrmContext db)
    {
        try
        {
            await using var unused = await OrmLite.OpenAsync(new OrmLiteOptions
            {
                Provider = "sqlite",
                Path = ":memory:",
                Pooling = false,
                ReplicaDataSource = db.DataSource,
            });
            return false;
        }
        catch (InvalidOperationException error)
            when (error.Message.Contains("does not route reads to a replica", StringComparison.Ordinal))
        {
            return true;
        }
    }

    private static LedgerAccount Account(string owner) => new() { Id = Guid.NewGuid(), Owner = owner };
}
