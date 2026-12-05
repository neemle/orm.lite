using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// Records every statement event of one context; maintenance assertions read the Maintenance ones.
internal sealed class MaintenanceSink : IOrmDiagnosticsSink
{
    private readonly ConcurrentQueue<StatementEvent> _statements = new();

    public void OnStatement(StatementEvent statement) => _statements.Enqueue(statement);

    public void OnTransaction(TransactionEvent transaction)
    {
    }

    // Every statement event, whatever its kind: a call that reports only its own command shows no other.
    internal IReadOnlyList<StatementEvent> All => [.. _statements];

    internal IReadOnlyList<StatementEvent> Maintenance => [.. _statements.Where(s => s.Kind ==
        StatementKind.Maintenance)];
}
