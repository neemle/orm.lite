using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator.GraphSave;

internal static class SaveBindingEmitter
{
    internal const string Runtime = "global::Neemle.OrmLite.";

    // ORML-120/121: a graph writes the key it is given and checks no version, so an entity whose key the database produces
    // or that carries a row version gets no binding (ORMLITE043 names the SaveAsync call; the runtime refuses the type).
    internal static bool Supported(Entity e) => e.Managed && !e.IsView && GraphEmitter.Supported(e)
        && e.SaveSafety is { PhysicalValuesSafe: true } && e.LoadingPolicy is null
        && OrmGenerator.FirstKey(e)!.Type != "Json" && SafeSoft(e.Soft)
        && e.GeneratedMarks.IsDefaultOrEmpty && e.VersionMarks.IsDefaultOrEmpty;

    private static bool SafeSoft(OrmGenerator.SoftDeclaration? soft) => soft is null || soft.Platform
        && !soft.TenantDeclared && soft.LabelName is null && soft.OwnerColumns.IsEmpty
        && soft.PinnedColumns.IsEmpty && soft.StatusColumns.IsEmpty && soft.UnversionedColumns.IsEmpty;

    internal static CsMethod Registration(Entity e, SaveNavigation[] relations)
    {
        var key = OrmGenerator.FirstKey(e)!;
        var entity = Cs.Type(e.Full);
        var bound = ArrayOf(Cs.Generic(Runtime + "GraphSaveRelationBinding", entity),
            relations.Select(r => r.Binding));
        var binding = New(Cs.Generic(Runtime + "GraphSaveEntityBinding", entity, Cs.Type(key.Cs)),
            Cs.Id("Descriptor"), Cs.Id("Values"), Selector(Cs.Id("e").Dot("@" + key.Name)), Cs.Id("Map"), bound);
        var register = Syn.Qualified(Runtime + "GraphSaveModel").Dot("Register").Of(binding);
        return new CsMethod(Cs.Void, "RegisterSave")
        {
            Modifiers = new Values<string>(new[] { "internal", "static" }),
            Body = new CsBody(Cs.Statement(register)),
        };
    }

    internal static CsExpression New(CsType type, params CsExpression[] arguments) =>
        new(ExpressionKind.New, "", new Values<CsExpression>(arguments)) { Type = type };

    internal static CsExpression ArrayOf(CsType element, IEnumerable<CsExpression> items) =>
        new(ExpressionKind.Array, "", Values<CsExpression>.Empty)
        {
            Type = element,
            Initializer = new CsExpression(ExpressionKind.Initializer, "", new Values<CsExpression>(items)),
        };

    internal static CsExpression Selector(CsExpression body) =>
        Cs.Lambda(body, Cs.LambdaParameter("e")) with { IsStatic = true };

    internal static CsExpression Literal(string value) =>
        new(ExpressionKind.Literal, Text(value), Values<CsExpression>.Empty);

    internal static string Text(string value) => SymbolDisplay.FormatLiteral(value, true);
}
