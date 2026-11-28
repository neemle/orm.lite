namespace Neemle.OrmLite.Nodes;

/// <summary>The additive visitor of <see cref="GeneratedKeyColumn"/>; an existing INodeVisitor keeps compiling.</summary>
public interface IGeneratedKeyNodeVisitor : INodeVisitor
{
    void Visit(GeneratedKeyColumn node);
}
