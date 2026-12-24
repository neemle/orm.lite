namespace Neemle.OrmLite.Nodes;

public partial interface INodeVisitor
{
    void Visit(TypeRef node);
    void Visit(RawSql node);
    void Visit(BareLit node);
    void Visit(NamedParam node);
    void Visit(ColumnDef node);
    void Visit(TablePrimaryKey node);
    void Visit(ForeignKeyDef node);
    void Visit(UniqueDef node) => throw Unsupported(this, node);
    void Visit(CheckDef node) => throw Unsupported(this, node);
    void Visit(CreateTable node);
    void Visit(DropTable node);
    void Visit(AddColumn node);
    void Visit(DropColumn node);
    void Visit(RenameColumn node);
    void Visit(CreateIndex node);
    void Visit(DropIndex node);
    void Visit(CreateView node);
    void Visit(DropView node);
    void Visit(DropTrigger node) => throw Unsupported(this, node);
    void Visit(DropFunction node) => throw Unsupported(this, node);
    void Visit(AddForeignKey node);
    void Visit(DropForeignKey node);
    void Visit(AddConstraint node) => throw Unsupported(this, node);
    void Visit(DropConstraint node) => throw Unsupported(this, node);
    void Visit(DataRow node);
    void Visit(InsertData node);
    void Visit(InsertSelect node) => throw Unsupported(this, node);
    void Visit(DeleteData node);
    void Visit(UpdateData node) => throw Unsupported(this, node);
    void Visit(DeleteDataWhere node) => throw Unsupported(this, node);
    void Visit(ConvertForeignKeyAction node);
    void Visit(ConvertToLiveOnlyIndex node);
    void Visit(SoftDeleteColumn node);
    void Visit(Script node);
    void Visit(SessionLock node);
    void Visit(SetComment node) => throw Unsupported(this, node);
    void Visit(ReconcileIndex node);
    void Visit(ReconcileIndexes node);
    void Visit(RenameTable node) => throw Unsupported(this, node);
    void Visit(CreateSequence node) => throw Unsupported(this, node);
    void Visit(DropSequence node) => throw Unsupported(this, node);
    void Visit(AlterColumn node) => throw Unsupported(this, node);
    void Visit(NextValue node) => throw Unsupported(this, node);
}
