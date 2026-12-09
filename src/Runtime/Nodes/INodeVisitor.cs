namespace Neemle.OrmLite.Nodes;

public partial interface INodeVisitor
{
    void Visit(Star node);
    void Visit(NullLit node);
    void Visit(ClockNow node);
    void Visit(NewUuid node) => throw Unsupported(this, node);
    void Visit(BoolLit node);
    void Visit(IntLit node);
    void Visit(DecimalLit node) => throw Unsupported(this, node);
    void Visit(StringLit node);
    void Visit(AliasRef node);
    void Visit(TableRef node);
    void Visit(Param node);
    void Visit(RowLock node);
    void Visit(ColumnRef node);
    void Visit(And node);
    void Visit(Or node);
    void Visit(Not node);
    void Visit(Group node);
    void Visit(Compare node);
    void Visit(IsNull node);
    void Visit(IsNotNull node);
    void Visit(InList node);
    void Visit(InSubquery node);
    void Visit(Like node);
    void Visit(ILike node);
    void Visit(Exists node);
    void Visit(ScalarSubquery node);
    void Visit(Call node);
    void Visit(Aggregate node);
    void Visit(CountFiltered node);
    void Visit(Cast node);
    void Visit(CaseWhen node);
    void Visit(Aliased node);
    void Visit(AnyOf node);
    void Visit(NullSafeEquals node);
    void Visit(Comparable node);
    void Visit(JsonKeyText node);
    void Visit(JsonKeyExists node);
    void Visit(JsonArrayContainsString node);
    void Visit(JsonArrayContainsAny node);
    void Visit(OptionRank node);
    void Visit(MovedNumberOrEpochMillis node);
    void Visit(CustomFieldRead node) => throw Unsupported(this, node);
    void Visit(CustomFieldOperand node) => throw Unsupported(this, node);
    void Visit(OrderTerm node);
    void Visit(OrderBy node);
    void Visit(Where node);
    void Visit(Limit node);
    void Visit(Offset node);
    void Visit(InnerJoin node);
    void Visit(Select node);
    void Visit(Assignment node);
    void Visit(ValuesRow node);
    void Visit(Returning node);
    void Visit(ConflictUpdate node);
    void Visit(Conflict node);
    void Visit(Insert node);
    void Visit(Update node);
    void Visit(Delete node);
    void Visit(Plus node);
    void Visit(Coalesce node);
    void Visit(ClockPlusMinutes node);
    void Visit(NamedLock node);
    void Visit(JsonDocumentOrEmpty node);
    void Visit(JsonConcat node);
    void Visit(JsonRemoveKey node);
    void Visit(JsonObjectOf node);
    void Visit(JsonIntOrZero node);
    void Visit(With node) => throw Unsupported(this, node);
    void Visit(CommonTable node) => throw Unsupported(this, node);
    void Visit(UnionAll node) => throw Unsupported(this, node);

    // The one refusal every default body uses: a visitor written before a node existed is told which node and
    // which visitor, once, at the first such node. Internal, so the interface keeps one public overload per node.
    internal static NotSupportedException Unsupported(INodeVisitor visitor, Node node) =>
        new($"{node.Name} is not supported by {visitor.GetType().Name}: it has no Visit({node.Name}); " +
            "implement the member, or forward it to the visitor this one wraps.");
}
