using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The expression that reads one column's value off an entity instance in the generated Values method: the property
/// itself, or for an embedded leaf the leaf of its container (null when a nullable container is null).
/// </summary>
internal static class MappingValues
{
    /// <summary>Every value of a row, in the order of the descriptor's columns (the discriminator last).</summary>
    internal static CsExpression[] Row(Entity e)
    {
        var values = e.Props.Select(Of);
        return (e.Family is { } f ? values.Append(SingleTableEmitter.Value(e, f)) : values).ToArray();
    }

    private static CsExpression Of(Prop p) => p.Variant is { } variant
        ? SingleTableEmitter.VariantValue(variant, Read(Cs.Id("v"), p))
        : Read(Cs.Id("e"), p);

    private static CsExpression Read(CsExpression owner, Prop p) => p.Embedded is { } leaf
        ? owner.Member(leaf.Container).Member(leaf.Leaf) with { ConditionalAccess = leaf.ContainerNullable }
        : owner.Member(p.Name);
}
