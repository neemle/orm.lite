using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using Family = Neemle.OrmLite.Generator.OrmGenerator.Family;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The generated code of a single-table family: the discriminator column of the descriptor and its value in Values,
/// and the root Map that reads the discriminator and hands the row to the Map of the variant it names.
/// </summary>
internal static class SingleTableEmitter
{
    internal static CsExpression Discriminator(CsExpression descriptor, Entity e) => e.Family is { } f
        ? descriptor.Dot("Discriminator").Of(Syn.Str(f.Column), f.Value is null ? Syn.Null : Syn.Str(f.Value))
        : descriptor;

    /// <summary>The discriminator value of an instance: the variant's own, or for the root its runtime type's.</summary>
    internal static CsExpression Value(Entity e, Family f) => f.Value is { } value
        ? Syn.Str(value)
        : Cs.SwitchExpression(Cs.Id("e"),
            [.. f.Members.Select(m => Cs.Arm(Cs.TypePattern(Cs.Type(m.Full)), Syn.Str(m.Value), null!)),
             Cs.Arm(Cs.DiscardPattern(), Cs.ThrowExpression(Unknown(e, Cs.Id("e").Dot("GetType").Of().Dot("FullName"))), null!)]);

    /// <summary>A variant's own column read off a root instance: its value when the instance is that variant, else null.</summary>
    internal static CsExpression VariantValue(string variant, CsExpression value) =>
        Cs.SwitchExpression(Cs.Id("e"),
            Cs.Arm(Cs.DeclarationPattern(Cs.Type(variant), "v"), value, null!),
            Cs.Arm(Cs.DiscardPattern(), Syn.Null, null!));

    internal static CsTree Dispatch(Entity e, Family f)
    {
        var reader = Cs.Id("r");
        var kind = reader.Dot("GetString").Of(reader.Dot("GetOrdinal").Of(Syn.Str(f.Column)));
        // A value two variants declare is ORMLITE052 and fails the build; its first variant keeps the one arm the value
        // has, so the generated code still compiles and the family's error is the one the build reports.
        var arms = f.Members.DistinctBy(m => m.Value, System.StringComparer.Ordinal)
            .Select(m => Cs.Arm(Cs.ConstantPattern(Syn.Str(m.Value)), Cs.Id(m.Type + "Orm").Dot("Map").Of(reader), null!))
            .Append(Cs.Arm(Cs.VarPattern("k"), Cs.ThrowExpression(Unknown(e, Cs.Id("k"))), null!));
        return Cs.Tree(Syn.SymReturn(Cs.SwitchExpression(kind, [.. arms])));
    }

    private static CsExpression Unknown(Entity e, CsExpression value) =>
        Syn.Static("SingleTable", "Unknown").Of(Cs.Id("Descriptor"), value);
}
