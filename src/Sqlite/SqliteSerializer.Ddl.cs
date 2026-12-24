using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer : ISqliteVisitor
{
    public override void Visit(TypeRef node)
    {
        switch (node.Kind)
        {
            case ColumnType.Uuid:
            case ColumnType.Text:
            case ColumnType.Timestamp:
            case ColumnType.Date:
            case ColumnType.Json:
                W.Atom("text");
                break;
            case ColumnType.Int32:
            case ColumnType.Int64:
                W.Atom("integer");
                break;
            case ColumnType.Bool:
                W.Atom("boolean");
                break;
            case ColumnType.Double:
                W.Atom("real");
                break;
            case ColumnType.Decimal when SqliteDecimal.Accepts(node):
                W.Atom("text");
                break;
            case ColumnType.Decimal:
                throw SqliteDecimal.Refusal(node);
            default:
                throw new NotSupportedException($"{nameof(SqliteSerializer)} has no spelling for the column type {node.Kind}.");
        }
    }

    public override void Visit(ColumnDef node)
    {
        W.Ident(node.Column);
        Write(node.Type);
        if (node.Type is TypeRef { Kind: ColumnType.Json })
            W.Atom(SqliteJsonDataLiterals.CheckKeyword).Open().Func(SqliteJsonDataLiterals.ValidityFunction).Ident(node.Column).Close().Close();
        if (node.Type is TypeRef { Kind: ColumnType.Decimal } decimalType)
        {
            W.Atom(SqliteDecimal.CollateKeyword).Atom(SqliteDecimal.Collation);
            W.Atom(SqliteJsonDataLiterals.CheckKeyword).Open().Func(SqliteDecimal.FitsFunction).Ident(node.Column)
                .Comma().Int(decimalType.Precision).Comma().Int(decimalType.Scale).Close().Close();
        }
        if (!node.Nullable || node.PrimaryKey) W.Kw(Kw.Not).Kw(Kw.Null);
        if (node.PrimaryKey) W.Ddl(DdlKw.Primary).Kw(Kw.Key);
        if (node.Generated) WriteGenerated(node);
        if (node.Default is not null)
        {
            W.Ddl(DdlKw.Default);
            var json = node.Default is Cast { Type: CastType.Json, Operand: StringLit document } ? document : null;
            WriteDefault(json ?? node.Default);
        }
        if (node.Check is not null) Write(node.Check);
    }

    // ORML-120: an integer PRIMARY KEY is SQLite's rowid, filled in when an insert leaves it out. AUTOINCREMENT never
    // hands out a key again after its row is deleted; an int key is held to the int range, so an insert past it fails
    // on the constraint instead of committing a row the entity cannot address.
    private void WriteGenerated(ColumnDef node)
    {
        W.Atom("AUTOINCREMENT");
        if (node.Type is TypeRef { Kind: ColumnType.Int32 })
            W.Atom(SqliteJsonDataLiterals.CheckKeyword).Open().Ident(node.Column).Atom("<=").Int(int.MaxValue).Close();
    }

    public override void Visit(AddColumn node)
    {
        WriteAlterTable(node.Table);
        W.Ddl(DdlKw.Add).Ddl(DdlKw.Column);
        Write(node.Column);
    }

    public override void Visit(DropColumn node)
    {
        WriteAlterTable(node.Table);
        W.Ddl(DdlKw.Drop).Ddl(DdlKw.Column).Ident(node.Column);
    }

    public override void Visit(AddForeignKey node) => throw Planned(node);

    public override void Visit(AddConstraint node) => throw Planned(node);

    public override void Visit(DropForeignKey node) => throw Planned(node);

    public override void Visit(DropConstraint node) => throw Planned(node);

    public override void Visit(AlterColumn node) => throw Planned(node);

    private static NotSupportedException Planned(Node node) =>
        new NotSupportedException($"{node.Name} is planned against the live catalog by provider 'sqlite' and has no statement of its own; run it through MigrationRunner.");

    public void Visit(SqlitePragma node)
    {
        W.Atom("PRAGMA").Atom(node.Pragma);
        if (node.Argument is not null) W.CallOpen().Ident(node.Argument).Close();
        if (node.Value is not null) W.Atom("=").Atom(node.Value);
    }

    public void Visit(SqliteStored node) => W.Atom(node.Text);

    public void Visit(SqliteCreateTableFrom node)
    {
        W.Ddl(DdlKw.Create).Ddl(DdlKw.Table).Ident(node.Table).Open();
        WriteSeparated(node.Definitions);
        W.Close();
        if (node.Tail.Length > 0) W.Atom(node.Tail);
    }

    public void Visit(SqliteCopyRows node)
    {
        if (!node.Rebuild)
        {
            Changes(node.From);
            Changes(node.To);
        }
        W.Ddl(DdlKw.Insert).Ddl(DdlKw.Into).Ident(node.To);
        WriteColumnList(node.Columns);
        W.Kw(Kw.Select);
        WriteSeparated(node.Columns);
        W.Kw(Kw.From).Ident(node.From);
    }

    public void Visit(SqliteRenameTable node)
    {
        WriteAlterTable(node.From);
        W.Ddl(DdlKw.Rename).Ddl(DdlKw.To).Ident(node.To);
    }

    public void Visit(SqliteDropObject node)
    {
        W.Ddl(DdlKw.Drop).Atom(node.Kind);
        WriteIfExists();
        if (node.Schema is not null) W.Ident(node.Schema).Dot();
        W.Ident(node.Object);
    }

    public void Visit(SqliteDuplicateKeys node)
    {
        W.Kw(Kw.Select).Int(1).Kw(Kw.From).Ident(node.Table).Kw(Kw.Where);
        WriteConjunction(node.KeyColumns.Select(c => (Node)new IsNotNull(c)));
        W.Atom("GROUP").Kw(Kw.By);
        WriteSeparated(node.KeyTerms);
        W.Atom("HAVING").Func("count").Atom("*").Close().Atom(">").Int(1).Kw(Kw.Limit).Int(1);
    }
}
