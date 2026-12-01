using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The Map assignment of one embedded container, emitted at its first leaf: a new instance of the container class with
/// every leaf read from its own column, or null for a nullable container whose leaves are all NULL.
/// </summary>
internal static class EmbeddedMap
{
    internal static CsNode? Assignment(Prop[] properties, int at, string table, string keyColumn, bool init)
    {
        var first = properties[at].Embedded!;
        if (properties.Take(at).Any(p => p.Embedded?.Container == first.Container)) return null;
        var leaves = Enumerable.Range(0, properties.Length)
            .Where(i => properties[i].Embedded?.Container == first.Container).ToArray();
        var assignments = leaves.Select(i => (CsNode)Syn.SymAssign(
            Syn.Sym(properties[i].Embedded!.Leaf), Read(properties[i], i, table, keyColumn))).ToArray();
        CsNode value = Cs.Symbol(new()
        {
            Type = Cs.Type(first.ContainerFull),
            AsNew = true,
            Arguments = Cs.Compound(),
            Initializer = Cs.Symbol(new() { AsInitializer = true, Parts = new Values<CsNode>(assignments) }),
        });
        if (first.ContainerNullable)
            value = Syn.SymChoose(leaves.Select(i => (CsNode)IsNull(i)).Aggregate(And), Syn.SymNull, value);
        return Syn.SymAssign(init ? Syn.Sym(first.Container) : Syn.SymMember(Syn.Sym("e"), first.Container), value);
    }

    private static CsNode Read(Prop p, int i, string table, string keyColumn)
    {
        var read = MapEmitter.ReadOf(p, Syn.Sym("o" + i), table, keyColumn);
        return p.Embedded!.LeafNullable ? Syn.SymChoose(IsNull(i), Syn.SymNull, read) : read;
    }

    private static CsSymbol IsNull(int i) => Syn.SymCall(Syn.Sym("r"), "IsDBNull", Syn.Sym("o" + i));

    private static CsNode And(CsNode left, CsNode right) =>
        Cs.Symbol(new() { Operator = CsOperator.AndAlso, Parts = new Values<CsNode>(new[] { left, right }) });
}
