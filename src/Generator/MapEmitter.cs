using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Neemle.CSharpComposer.Rendering;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Emits the Map method of an entity, which turns a data reader row into an instance: the ordinal of each column,
/// the construction with the init-only members, and the assignment of each other member. An entity that cannot be
/// built gets a Map that throws instead.
/// </summary>
internal static class MapEmitter
{
    private static readonly Dictionary<string, string> Getters = new()
    {
        ["Int32"] = "GetInt32",
        ["Int64"] = "GetInt64",
        ["Boolean"] = "GetBoolean",
        ["Double"] = "GetDouble",
        ["Decimal"] = "GetDecimal",
        ["DateTime"] = "GetDateTime",
        ["Guid"] = "GetGuid",
    };

    internal static CsTree MapBody(Entity e, CsType entity, Prop? key)
    {
        if (e.Family is { Value: null } family) return SingleTableEmitter.Dispatch(e, family);
        if (Buildability.IsUnbuildable(e)) return UnbuildableBody(e);
        if (JsonCodecBinding.Unbound(e)) return Throws(UnboundText(e));
        var keyColumn = key?.Column ?? "";
        var properties = ReadProperties(e);
        var initialised = properties.Any(p => p.InInit);
        var body = new List<CsNode>();
        if (!initialised) body.Add(Syn.SymVar("e", Syn.SymNew(entity)));
        for (var i = 0; i < properties.Length; i++)
            body.Add(Syn.SymVar("o" + i,
                Syn.SymCall(Syn.Sym("r"), "GetOrdinal", Syn.SymValue(properties[i].Column))));
        if (initialised)
            body.Add(Syn.SymVar("e", ConstructedWith(entity, AssignmentsOf(e, keyColumn, true))));
        body.AddRange(AssignmentsOf(e, keyColumn, false));
        body.Add(Syn.SymReturn(Syn.Sym("e")));
        return Cs.Tree(body.ToArray());
    }

    private static Prop[] ReadProperties(Entity e) =>
        e.Props.Concat(e.Calculated.Select(c => c.Property)).ToArray();

    private static CsTree UnbuildableBody(Entity e) => Throws(Buildability.ThrowText(e));

    internal static CsTree Throws(string text) =>
        Cs.Tree(Syn.SymThrow(Syn.SymNew(Syn.Sys("NotSupportedException"), Syn.SymValue(text))));

    internal static string UnboundText(Entity e) =>
        e.Type + " has a [JsonColumn] property and no usable JSON codec is bound (the OrmLiteJsonCodec build property), "
        + "so it can be neither read nor written";

    private static CsSymbol ConstructedWith(CsType entity, IEnumerable<CsNode> assignments) =>
        Cs.Symbol(new()
        {
            Type = entity,
            AsNew = true,
            Arguments = Cs.Compound(),
            Initializer = Cs.Symbol(new() { AsInitializer = true, Parts = new Values<CsNode>(assignments.ToArray()) }),
        });

    private static IEnumerable<CsNode> AssignmentsOf(Entity e, string keyColumn, bool init)
    {
        var properties = ReadProperties(e);
        for (var i = 0; i < properties.Length; i++)
        {
            var p = properties[i];
            if (p.InInit != init) continue;
            if (p.Embedded is not null)
            {
                if (EmbeddedMap.Assignment(properties, i, e.Table, keyColumn, init) is { } container)
                    yield return container;
                continue;
            }
            var ordinal = Syn.Sym("o" + i);
            var read = ReadOf(p, ordinal, e.Table, keyColumn);
            CsNode value = p.Nullable
                ? Syn.SymChoose(Syn.SymCall(Syn.Sym("r"), "IsDBNull", ordinal), Syn.SymNull, read)
                : read;
            yield return Syn.SymAssign(init ? Syn.Sym(p.Name) : Syn.SymMember(Syn.Sym("e"), p.Name), value);
        }
    }

    internal static CsNode ReadOf(Prop p, CsNode ordinal, string table, string keyColumn)
    {
        var reader = Syn.Sym("r");
        if (Getters.TryGetValue(p.Read, out var getter)) return Syn.SymCall(reader, getter, ordinal);
        return p.Read switch
        {
            "Date" => Syn.SymGeneric(reader, "GetFieldValue", [Syn.Sys("DateOnly")], ordinal),
            "Enum" => Syn.SymGeneric(
                Syn.Sym("OrmEnum"), "Read", [Cs.Type(p.Cs)],
                reader, ordinal, Syn.SymValue(table), Syn.SymValue(p.Column), Syn.SymValue(keyColumn)),
            "Jsonb" => Syn.SymCall(Syn.Sym("Jsonb"), "FromStorage", Syn.SymCall(reader, "GetString", ordinal)),
            JsonCodecBinding.ReadKind => Syn.SymGeneric(
                Syn.SymQualified(p.Codec!), "Read", [p.JsonType!.ToCs()], Syn.SymCall(reader, "GetString", ordinal)),
            _ => Syn.SymCall(reader, "GetString", ordinal),
        };
    }
}
