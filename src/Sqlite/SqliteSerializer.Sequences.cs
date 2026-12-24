using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer
{
    public override void Visit(NextValue node)
    {
        var count = new Param(0, node.Count);
        W.Atom(SqliteSequenceDataLiterals.Advance);
        Write(count);
        W.Atom(SqliteSequenceDataLiterals.ByName);
        Write(new Param(1, node.Sequence));
        W.Atom(SqliteSequenceDataLiterals.RisingSteps);
        Write(count);
        W.Atom(SqliteSequenceDataLiterals.RisingStart);
        Write(count);
        W.Atom(SqliteSequenceDataLiterals.FallingSteps);
        Write(count);
        W.Atom(SqliteSequenceDataLiterals.FallingStart);
        Write(count);
        W.Atom(SqliteSequenceDataLiterals.Reserved);
    }
}
