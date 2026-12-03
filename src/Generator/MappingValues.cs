using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The expression that reads one column's value off an entity instance in the generated Values method: the property
/// itself, or for an embedded leaf the leaf of its container (null when a nullable container is null; a non-nullable
/// container that holds null is refused with an ArgumentException naming it).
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
        ? SingleTableEmitter.VariantValue(variant, Value(Cs.Id("v"), p))
        : Value(Cs.Id("e"), p);

    // A [JsonColumn] value is written as its document through Neemle.JsonLite's codec (ORML-159, ORML-309).
    private static CsExpression Value(CsExpression owner, Prop p)
    {
        var value = Read(owner, p);
        if (CustomFieldsBinding.IsCustom(p))
            return Syn.Qualified(Syn.LiteNamespace + "CustomFields").Dot("Document").Of(value);
        if (!JsonCodecBinding.IsJson(p)) return value;
        var type = p.JsonType!.ToCs();
        return Syn.Qualified(Syn.LiteNamespace + "JsonColumns").Dot("Document").OfTypes(type)
            .Of(value, Syn.Qualified(JsonCodecBinding.CodecType).Dot("Write").OfTypes(type));
    }

    private static CsExpression Read(CsExpression owner, Prop p) => p.Embedded switch
    {
        { ContainerNullable: true } leaf => owner.Member(leaf.Container).Member(leaf.Leaf) with { ConditionalAccess = true },
        { } leaf => Syn.Static("EmbeddedValue", "Required")
            .Of(owner.Member(leaf.Container), Syn.Str(leaf.Container)).Member(leaf.Leaf),
        _ => owner.Member(p.Name),
    };
}
