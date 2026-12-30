using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.OrmLite.Generator;

internal static class Syn
{
    internal const string LiteNamespace = "global::Neemle.OrmLite.";

    internal const string SystemNamespace = "global::System.";

    internal static CsType Lite(string name) => Cs.Type(LiteNamespace + name);

    internal static CsType Sys(string name) => Cs.Type(SystemNamespace + name);

    internal static CsType TaskType => Sys("Threading.Tasks.Task");

    internal static CsType TaskOf(CsType result) => Cs.Generic(SystemNamespace + "Threading.Tasks.Task", result);

    internal static CsType Connection => Sys("Data.Common.DbConnection");

    internal static CsType Reader => Sys("Data.Common.DbDataReader");

    internal static CsType Context => Lite("OrmContext");

    internal static CsExpression Str(string value) => Cs.Literal(value);

    internal static CsExpression Flag(bool value) => Cs.Literal(value);

    internal static CsExpression Null => Cs.Literal(null!);

    internal static CsExpression Spelled(string value) =>
        new(ExpressionKind.Literal, SymbolDisplay.FormatLiteral(value, true), Values<CsExpression>.Empty);

    internal static CsExpression Create(CsType type, params CsExpression[] arguments) =>
        new(ExpressionKind.New, "", new Values<CsExpression>(arguments)) { Type = type };

    internal static CsExpression CreateLite(string type, params CsExpression[] arguments) => Create(Lite(type), arguments);

    internal static CsExpression[] Strs(IEnumerable<string> values) => values.Select(Str).ToArray();

    internal static CsExpression OfTypes(this CsExpression expression, params CsType[] types) =>
        expression with { TypeArguments = new Values<CsType>(types) };

    internal static CsExpression Dot(this CsExpression expression, string member) => expression.Member(member);

    internal static CsExpression Of(this CsExpression expression, params CsExpression[] arguments) =>
        expression.Call(arguments);

    internal static CsExpression Static(string type, string member) => Cs.Id(type).Member(member);

    /// <summary>A name written global::A.B, as an expression.</summary>
    internal static CsExpression Qualified(string name)
    {
        var parts = Parts(name);
        var e = Cs.Id("global").Member(parts[0]) with { AliasAccess = true };
        foreach (var part in parts.Skip(1)) e = e.Member(part);
        return e;
    }

    /// <summary>A name written global::A.B, as a symbol.</summary>
    internal static CsSymbol SymQualified(string name)
    {
        var parts = Parts(name);
        var s = Cs.Symbol(parts[0], new() { Target = Sym("global"), AliasAccess = true });
        foreach (var part in parts.Skip(1)) s = SymMember(s, part);
        return s;
    }

    private static string[] Parts(string name) => name.Substring(SymbolFacts.GlobalPrefix.Length).Split('.');

    internal static CsStatement GiveAwaited(CsExpression expression) => Cs.Return(Cs.Await(expression));

    internal static CsSymbol Sym(string name) => Cs.Symbol(name);

    internal static CsSymbol SymMember(CsNode target, string name) => Cs.Symbol(name, new() { Target = target });

    internal static CsSymbol SymCall(CsNode target, string name, params CsNode[] arguments) =>
        Cs.Symbol(name, new() { Target = target, AsCall = true, Arguments = Cs.Compound(arguments) });

    internal static CsSymbol SymGeneric(CsNode target, string name, CsType[] types, params CsNode[] arguments) =>
        Cs.Symbol(new()
        {
            AsCall = true,
            Target = Cs.Symbol(name, new() { Target = target, TypeArguments = new Values<CsType>(types) }),
            Arguments = Cs.Compound(arguments),
        });

    internal static CsSymbol SymNew(CsType type, params CsNode[] arguments) =>
        Cs.Symbol(new() { Type = type, AsNew = true, Arguments = Cs.Compound(arguments) });

    internal static CsSymbol SymVar(string name, CsNode value) =>
        Cs.Symbol(name, new() { AsVar = true, Value = value });

    internal static CsSymbol SymAssign(CsNode target, CsNode value) =>
        Cs.Symbol(new() { AsAssignment = true, Target = target, Value = value });

    internal static CsSymbol SymChoose(CsNode condition, CsNode whenTrue, CsNode whenFalse) =>
        Cs.Symbol(new() { AsConditional = true, Parts = new Values<CsNode>(new[] { condition, whenTrue, whenFalse }) });

    internal static CsSymbol SymNull => Cs.Value(null!);

    internal static CsSymbol SymValue(object value) => Cs.Value(value);

    internal static CsInstruction SymReturn(CsNode value) =>
        Cs.Instruction(InstructionKind.Return, new() { Value = value });

    internal static CsInstruction SymThrow(CsNode value) =>
        Cs.Instruction(InstructionKind.Throw, new() { Value = value });
}
