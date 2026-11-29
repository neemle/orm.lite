using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Builders;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Emits the insert, update, get and delete members of a table's Orm class. Every write goes through the entity forms
/// of OrmExec, which run the entity's subscribers (ORML-127), fill a database-generated key (ORML-120) and keep the row
/// version (ORML-121). A composite key (ORML-119) is taken whole: one parameter per part, in key order.
/// </summary>
internal static class EntityWriteEmitter
{
    private const string VersionParameter = "version";

    internal static TypeBuilder<FileBuilder> Members(TypeBuilder<FileBuilder> cls, Entity e, CsType entity, Prop? key)
    {
        IReadOnlyList<Prop> parts = WriteModel.Composite(e) ? WriteModel.Parts(e) : key is null ? [] : [key];
        var version = WriteModel.Version(e);
        var hasSet = parts.Count > 0
            && e.Props.Any(p => !p.IsKey && p.Name != e.SoftDeleteColumn && p.Name != version?.Name);
        var composite = parts.Count > 1;
        cls = Insert(cls, e, entity, false);
        if (hasSet) cls = Update(cls, entity, version, composite, false);
        if (parts.Count > 0) cls = Delete(cls, entity, parts, version, false);
        cls = Insert(cls, e, entity, true);
        if (parts.Count == 0) return cls;
        cls = Get(cls, entity, parts, false);
        cls = Get(cls, entity, parts, true);
        if (hasSet) cls = Update(cls, entity, version, composite, true);
        return Delete(cls, entity, parts, version, true);
    }

    private static MethodBuilder<TypeBuilder<FileBuilder>> Start(
        TypeBuilder<FileBuilder> cls, CsType returns, string name, bool withConnection)
    {
        var method = cls.Method(returns, name).Public().Static().Async().Parameter(Syn.Context, "db");
        return withConnection ? method.Parameter(Syn.Connection, "conn") : method;
    }

    private static List<CsExpression> Head(bool withConnection) =>
        withConnection ? [Cs.Id("db"), Cs.Id("conn"), Cs.Id("Descriptor")] : [Cs.Id("db"), Cs.Id("Descriptor")];

    private static TypeBuilder<FileBuilder> Insert(TypeBuilder<FileBuilder> cls, Entity e, CsType entity, bool withConnection)
    {
        var args = Head(withConnection);
        args.Add(Cs.Id("e"));
        args.Add(Cs.Id("Values"));
        var generated = WriteModel.GeneratedKey(e);
        var version = WriteModel.Version(e);
        if (generated is not null || version is not null)
            args.Add(generated is null ? Syn.Null : Setter(generated, generated.Type == "Int32"));
        if (version is not null) args.Add(Setter(version, false));
        return Start(cls, Syn.TaskType, "InsertAsync", withConnection).Parameter(entity, "e")
            .Body(Cs.Statement(Cs.Await(Syn.Static("OrmExec", "InsertEntityAsync").Of(args.ToArray())))).End();
    }

    // (row, value) => row.P = value, narrowed with a checked conversion for an int key.
    private static CsExpression Setter(Prop p, bool narrow)
    {
        CsExpression value = Cs.Id("value");
        if (narrow) value = Cs.Id("System").Dot("Convert").Dot("ToInt32").Of(value);
        return Cs.Lambda(Cs.Assign(Cs.Id("row").Dot(p.Name), value), Cs.LambdaParameter("row"), Cs.LambdaParameter("value"));
    }

    private static TypeBuilder<FileBuilder> Update(
        TypeBuilder<FileBuilder> cls, CsType entity, Prop? version, bool composite, bool withConnection)
    {
        var args = Head(withConnection);
        args.Add(Cs.Id("e"));
        args.Add(Cs.Id("Values"));
        if (version is not null) args.Add(Setter(version, false));
        var call = Cs.Await(Syn.Static("OrmExec", "UpdateEntityAsync").Of(args.ToArray()));
        return Start(cls, composite ? Syn.TaskOf(Cs.Int) : Syn.TaskType, "UpdateAsync", withConnection)
            .Parameter(entity, "e")
            .Body(composite ? Cs.Return(call) : Cs.Statement(call)).End();
    }

    // The delete runs the entity's delete hooks around the statement (ORML-127): a single key without a version keeps the
    // scalar OrmExec.DeleteAsync, a composite or versioned key the complete-key form. Each hook gets its own copy of the
    // key, so no hook can change the row the statement deletes, and the After hooks run for exactly the subscribers whose
    // Before hooks ran.
    private static TypeBuilder<FileBuilder> Delete(
        TypeBuilder<FileBuilder> cls, CsType entity, IReadOnlyList<Prop> parts, Prop? version, bool withConnection)
    {
        var args = Head(withConnection);
        var scalar = parts.Count == 1 && version is null;
        args.Add(scalar ? Cs.Id("key") : KeyRow(parts));
        if (version is not null) args.Add(Cs.Id(VersionParameter));
        var method = KeyParameters(Start(cls, Syn.TaskOf(Cs.Int), "DeleteAsync", withConnection), parts);
        if (version is not null) method = method.Parameter(Cs.Type(version.Cs), VersionParameter);
        var delete = Cs.Await(Syn.Static("OrmExec", scalar ? "DeleteAsync" : "DeleteEntityAsync").Of(args.ToArray()));
        var before = Cs.Await(Syn.Static("OrmSubscribers", "BeforeDeleteAsync").OfTypes(entity).Of(Cs.Id("db"), KeyRow(parts)));
        var after = Syn.Static("OrmSubscribers", "AfterDeleteAsync").Of(before, KeyRow(parts), delete);
        return method.Body(Syn.GiveAwaited(after)).End();
    }

    private static TypeBuilder<FileBuilder> Get(
        TypeBuilder<FileBuilder> cls, CsType entity, IReadOnlyList<Prop> parts, bool withConnection)
    {
        var args = Head(withConnection);
        args.Add(parts.Count == 1 ? Cs.Id("key") : KeyRow(parts));
        args.Add(Cs.Id("Map"));
        var method = KeyParameters(Start(cls, Syn.TaskOf(entity.Nullable()), "GetAsync", withConnection), parts);
        var get = parts.Count == 1 ? "GetAsync" : "GetByKeyAsync";
        return method.Body(Syn.GiveAwaited(Syn.Static("OrmExec", get).Of(args.ToArray()))).End();
    }

    private static CsExpression KeyRow(IReadOnlyList<Prop> parts) =>
        Syn.Static("OrmExec", "Row").Of(ParameterNames(parts).Select(n => (CsExpression)Cs.Id(n)).ToArray());

    private static MethodBuilder<TypeBuilder<FileBuilder>> KeyParameters(
        MethodBuilder<TypeBuilder<FileBuilder>> method, IReadOnlyList<Prop> parts)
    {
        var names = ParameterNames(parts);
        for (var i = 0; i < parts.Count; i++) method = method.Parameter(Cs.Type(parts[i].Cs), names[i]);
        return method;
    }

    /// <summary>
    /// A single key is "key"; a composite part is its property in camel case, with "Key" appended while that is a C#
    /// keyword or the name of another parameter.
    /// </summary>
    internal static IReadOnlyList<string> ParameterNames(IReadOnlyList<Prop> parts)
    {
        if (parts.Count == 1) return ["key"];
        var taken = new HashSet<string> { "db", "conn", VersionParameter };
        var names = new List<string>();
        foreach (var p in parts)
        {
            var name = char.ToLowerInvariant(p.Name[0]) + p.Name.Substring(1);
            if (SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None) name += "Key";
            while (!taken.Add(name)) name += "Key";
            names.Add(name);
        }
        return names;
    }
}
