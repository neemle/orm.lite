using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

public enum Disposition
{
    Statement,
    Planned,
    Refused,
}

public static class SqliteDispositions
{
    // Statement means a static statement exists for the node (DdlCompiler.Compile renders it), not that the planner
    // passes it through: RenameColumn and RenameTable are planned against the live catalog and still render
    // statically.
    public static Disposition Of(Node node) => node switch
    {
        TypeRef or RawSql or BareLit or NamedParam or ColumnDef or TablePrimaryKey or ForeignKeyDef or UniqueDef or CheckDef or CreateTable or DropTable
            or RenameColumn or RenameTable or CreateIndex or DropIndex or DropView or DataRow or InsertData or InsertSelect or DeleteData
            or UpdateData or DeleteDataWhere or NextValue or Script => Disposition.Statement,
        AddColumn or DropColumn or AddForeignKey or AddConstraint or DropForeignKey or DropConstraint or ConvertForeignKeyAction or CreateView
            or ConvertToLiveOnlyIndex or SoftDeleteColumn or ReconcileIndex or ReconcileIndexes or DropTrigger or AlterColumn
            or CreateSequence or DropSequence => Disposition.Planned,
        SessionLock or SetComment or DropFunction => Disposition.Refused,
        SqliteNode => Disposition.Statement,
        _ => throw new NotSupportedException($"{node.Name} has no recorded disposition on provider 'sqlite'."),
    };

    internal static bool NativeAddable(ColumnDef column)
    {
        if (column.PrimaryKey || column.Check is not null) return false;
        return column.Default switch
        {
            null => column.Nullable,
            NullLit => column.Nullable,
            StringLit or IntLit or BoolLit or BareLit => true,
            Cast { Type: CastType.Json, Operand: StringLit } => true,
            _ => false,
        };
    }

    internal static bool MayRebuild(Node operation) => operation switch
    {
        AddForeignKey or AddConstraint or DropForeignKey or DropConstraint or ConvertForeignKeyAction or AlterColumn => true,
        AddColumn n => !NativeAddable(n.Column),
        Script n => n.Statements.Any(MayRebuild),
        _ => false,
    };
}

internal static class SqliteLowering
{
    internal static Node Lower(Node tree) => tree switch
    {
        AddColumn { IfNotExists: false } n when SqliteDispositions.NativeAddable(n.Column) => tree,
        DropColumn { IfExists: false } => tree,
        AddColumn or DropColumn or AddForeignKey or AddConstraint or DropForeignKey or DropConstraint or ConvertForeignKeyAction or CreateView or ConvertToLiveOnlyIndex or SoftDeleteColumn or ReconcileIndex or ReconcileIndexes or DropTrigger or AlterColumn or CreateSequence or DropSequence =>
            throw new NotSupportedException(
                $"{tree.Name} is planned against the live catalog by provider 'sqlite' and has no static statement; run it through MigrationRunner."),
        _ => tree,
    };
}
