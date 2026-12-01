using System.Data.Common;
using System.Globalization;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresProvider
{
    // One migration unit with the options its migration declared: the transaction begins, then each declared limit is set
    // for that transaction only (set_config with is_local), so it is gone at commit or rollback and nothing is restored.
    public async ValueTask<ProviderTransaction> BeginMigrationUnitAsync(
        DbConnection connection, DbDataSource source, MigrationOptions options, CancellationToken ct = default)
    {
        var transaction = await connection.BeginTransactionAsync(ct);
        try
        {
            if (options.LockMilliseconds is { } wait)
                await SetLocalAsync(connection, transaction, PostgresMigrationOptionsDataLiterals.LockSetting, wait, options.StatementSeconds, ct);
            if (options.StatementMilliseconds is { } run)
                await SetLocalAsync(connection, transaction, PostgresMigrationOptionsDataLiterals.StatementSetting, run, options.StatementSeconds, ct);
            return new ProviderTransaction(transaction, null);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private static async Task SetLocalAsync(
        DbConnection connection, DbTransaction transaction, string setting, int milliseconds, int? seconds,
        CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (seconds is { } limit) command.CommandTimeout = limit;
        command.CommandText = PostgresMigrationOptionsDataLiterals.Statement;
        command.AddParam(PostgresMigrationOptionsDataLiterals.NameParameter, setting);
        command.AddParam(
            PostgresMigrationOptionsDataLiterals.ValueParameter,
            milliseconds.ToString(CultureInfo.InvariantCulture) + PostgresMigrationOptionsDataLiterals.MillisecondUnit);
        await command.ExecuteNonQueryAsync(ct);
    }
}
