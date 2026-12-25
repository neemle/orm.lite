namespace Neemle.OrmLite.Tests.Streaming;

internal sealed class SdetStatementSink : IOrmDiagnosticsSink
{
    internal List<StatementEvent> Statements { get; } = [];
    internal List<TransactionEvent> Transactions { get; } = [];
    public void OnStatement(StatementEvent statement) => Statements.Add(statement);
    public void OnTransaction(TransactionEvent transaction) => Transactions.Add(transaction);
}
