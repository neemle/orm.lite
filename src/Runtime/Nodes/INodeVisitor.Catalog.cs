namespace Neemle.OrmLite.Nodes;

public partial interface INodeVisitor
{
    void Visit(ExistingTablesQuery node);
    void Visit(ConstraintColumnsOf node);
    void Visit(SoftTrashBranch node);
    void Visit(SoftTrashUnion node);
}
