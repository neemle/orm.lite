using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace OrmLiteDemo;

internal sealed class CappedSerializer : StandardSerializer
{
    public const int Cap = 2;

    public override void Visit(Limit node) => base.Visit(new Limit(Math.Min(node.Count, Cap)));

    public override void Visit(ILike node) => throw Refused(node);

    public override void Visit(AnyOf node) => throw Refused(node);

    public override void Visit(Comparable node) => throw Refused(node);

    public override void Visit(JsonKeyText node) => throw Refused(node);

    public override void Visit(JsonKeyExists node) => throw Refused(node);

    public override void Visit(JsonArrayContainsString node) => throw Refused(node);

    public override void Visit(JsonArrayContainsAny node) => throw Refused(node);

    public override void Visit(OptionRank node) => throw Refused(node);

    public override void Visit(MovedNumberOrEpochMillis node) => throw Refused(node);

    public override void Visit(ClockPlusMinutes node) => throw Refused(node);

    public override void Visit(NamedLock node) => throw Refused(node);

    public override void Visit(JsonDocumentOrEmpty node) => throw Refused(node);

    public override void Visit(JsonConcat node) => throw Refused(node);

    public override void Visit(JsonRemoveKey node) => throw Refused(node);

    public override void Visit(JsonObjectOf node) => throw Refused(node);

    public override void Visit(JsonIntOrZero node) => throw Refused(node);

    public override void Visit(ExistingTablesQuery node) => throw Refused(node);

    public override void Visit(ConstraintColumnsOf node) => throw Refused(node);

    private static NotSupportedException Refused(Node node) => new("the capped dialect has no " + node.Name + ".");
}
