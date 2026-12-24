using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteProvider : ISequenceLookup
{
    ISequenceLookup? ISqlProvider.SequenceLookup => this;

    Node ISequenceLookup.Table() =>
        new ExistingTablesQuery(new Param(0, new[] { SqliteDataLiterals.SequenceTable }));

    Node ISequenceLookup.Holding(string sequence) => new Select(
        [new ColumnRef(SqliteDataLiterals.SequenceNameColumn)],
        new TableRef(SqliteDataLiterals.SequenceTable),
        new Where(
        [
            new Compare(CompareOp.Equal, new ColumnRef(SqliteDataLiterals.SequenceNameColumn), new Param(0, sequence)),
        ]));
}
