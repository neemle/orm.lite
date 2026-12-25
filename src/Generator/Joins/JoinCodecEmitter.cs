using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator.Joins;

internal static class JoinCodecEmitter
{
    private const string Runtime = "global::Neemle.OrmLite.";

    /// <summary>
    /// Whether the entity gets join column registrations. A single-table family (its root or a variant) gets none: it is
    /// no join source (QueryJoinCapture refuses it), so registrations would only be emitted and never read.
    /// </summary>
    internal static bool Supported(Entity entity) => entity.Family is null && GraphEmitter.Supported(entity)
        && Scalar(OrmGenerator.FirstKey(entity)!);

    private static bool Scalar(Prop property) => property.Read is
        "Guid" or "String" or "Boolean" or "Int32" or "Int64" or "DateTime";

    internal static IEnumerable<CsStatement> Statements(Entity entity)
    {
        var key = OrmGenerator.FirstKey(entity)!;
        var properties = entity.Props.Where(Scalar).Concat(entity.Calculated.Select(c => c.Property));
        foreach (var property in properties)
        {
            var type = property.Nullable ? Cs.Type(property.Cs).Nullable() : Cs.Type(property.Cs);
            var read = MapEmitter.ReadOf(property, Syn.Sym("o"), entity.Table, key.Column);
            CsNode value = property.Nullable
                ? Syn.SymChoose(Syn.SymCall(Syn.Sym("r"), "IsDBNull", Syn.Sym("o")), Syn.SymNull, read) : read;
            var body = new CsBody { Tree = Cs.Tree(Syn.SymReturn(value)) };
            var map = Cs.Lambda(body, Cs.LambdaParameter("r"), Cs.LambdaParameter("o")) with { IsStatic = true };
            var name = new CsExpression(ExpressionKind.Literal,
                SymbolDisplay.FormatLiteral(property.Name, true), Values<CsExpression>.Empty);
            var entityType = Cs.Type(entity.Full);
            var binding = new CsExpression(ExpressionKind.New, "", new Values<CsExpression>(new[] { name, map }))
            {
                Type = Cs.Generic(Runtime + "JoinColumnBinding", entityType, type),
            };
            yield return Cs.Statement(Syn.Qualified(Runtime + "JoinModel").Dot("RegisterColumn")
                .OfTypes(entityType, type).Of(Cs.Id(entity.Type + "Orm").Dot("Descriptor"), binding));
        }
    }
}
