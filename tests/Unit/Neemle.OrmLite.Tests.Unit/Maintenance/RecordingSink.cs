using System.Collections;
using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

internal sealed class RecordingSink : IOrmDiagnosticsSink
{
    internal List<StatementEvent> Statements { get; } = [];

    public void OnStatement(StatementEvent statement) => Statements.Add(statement);

    public void OnTransaction(TransactionEvent transaction)
    {
    }
}
