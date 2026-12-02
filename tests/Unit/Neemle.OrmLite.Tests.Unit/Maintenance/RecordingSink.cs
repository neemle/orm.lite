using System.Collections;
using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

internal sealed class RecordingSink : IOrmDiagnosticsSink
{
    internal List<StatementEvent> Statements { get; } = [];

    // A test's look at the doubles at the instant the library reports (ORML-295): run before the event is recorded.
    internal Action<StatementEvent>? Observe { get; set; }

    public void OnStatement(StatementEvent statement)
    {
        Observe?.Invoke(statement);
        Statements.Add(statement);
    }

    public void OnTransaction(TransactionEvent transaction)
    {
    }
}
