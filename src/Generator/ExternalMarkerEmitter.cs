using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Builders;
using Neemle.CSharpComposer.Model;
using Neemle.CSharpComposer.Rendering;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using ExternalMarker = Neemle.OrmLite.Generator.OrmGenerator.ExternalMarker;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Generates into each [ExternalMapping] marker class the repository members of its model: every member forwards to the
/// model's ordinary generated repository (ModelOrm), so the marker and ModelOrm share one descriptor and one behaviour.
/// </summary>
internal static class ExternalMarkerEmitter
{
    private static readonly RenderOptions RenderOptions = new();

    internal static void Emit(SourceProductionContext spc, ImmutableArray<Entity> entities)
    {
        foreach (var e in entities)
            if (e.Marker is { } marker)
                spc.AddSource("OrmLite.ExternalMapping." + Full(marker) + ".g.cs", Source(e, marker));
    }

    private static string Full(ExternalMarker m) => m.Namespace.Length == 0 ? m.Name : m.Namespace + "." + m.Name;

    private static string Source(Entity e, ExternalMarker marker)
    {
        var file = Cs.Document().Header(EntityEmitter.Header).Nullable(NullableMode.Enable);
        if (marker.Namespace.Length > 0) file = file.Namespace(marker.Namespace);
        // global:: qualified, so a marker or namespace named Neemle cannot capture the reference
        var orm = (Cs.Id("global").Member("Neemle") with { AliasAccess = true })
            .Member("OrmLite").Member("Generated").Member(e.Type + "Orm");
        var entity = Cs.Type(e.Full);
        var key = OrmGenerator.KeyedApiWithheld(e) ? null : OrmGenerator.FirstKey(e);
        var cls = file.Class(marker.Name).Static().Partial()
            .Field(Cs.Type("string"), "Table").Public().Const().Initialize(Syn.Str(e.Table)).End();
        var descriptor = cls.Field(Syn.Lite("EntityDescriptor"), "Descriptor");
        cls = (e.Access == "public" ? descriptor.Public() : descriptor.Internal()).Static().ReadOnly()
            .Initialize(orm.Member("Descriptor")).End();
        var db = (Syn.Context, "db");
        var conn = (Syn.Connection, "conn");
        var it = (entity, "e");
        cls = Forward(cls, e, orm, entity, "Map", (Syn.Reader, "r"));
        cls = Forward(cls, e, orm, Cs.Type("object").Nullable().Array(), "Values", it);
        cls = Forward(cls, e, orm, Cs.Type("string"), "Column", (Cs.Type("string"), "prop"));
        cls = Forward(cls, e, orm, Cs.Generic(Syn.LiteNamespace + "Query", entity), "Query", db);
        cls = Forward(cls, e, orm, Syn.TaskType, "InsertAsync", db, it);
        cls = Forward(cls, e, orm, Syn.TaskType, "InsertAsync", db, conn, it);
        if (key is not null)
        {
            var k = (Cs.Type(key.Cs), "key");
            if (e.Props.Any(p => !p.IsKey && p.Name != e.SoftDeleteColumn))
            {
                cls = Forward(cls, e, orm, Syn.TaskType, "UpdateAsync", db, it);
                cls = Forward(cls, e, orm, Syn.TaskType, "UpdateAsync", db, conn, it);
            }
            cls = Forward(cls, e, orm, Syn.TaskOf(entity.Nullable()), "GetAsync", db, k);
            cls = Forward(cls, e, orm, Syn.TaskOf(entity.Nullable()), "GetAsync", db, conn, k);
            cls = Forward(cls, e, orm, Syn.TaskOf(Cs.Int), "DeleteAsync", db, k);
            cls = Forward(cls, e, orm, Syn.TaskOf(Cs.Int), "DeleteAsync", db, conn, k);
        }
        return cls.End().Render(RenderOptions);
    }

    private static TypeBuilder<FileBuilder> Forward(TypeBuilder<FileBuilder> cls, Entity e, CsExpression orm,
        CsType returns, string name, params (CsType Type, string Name)[] parameters)
    {
        var method = cls.Method(returns, name);
        method = (e.Access == "public" ? method.Public() : method.Internal()).Static();
        foreach (var (type, parameter) in parameters) method = method.Parameter(type, parameter);
        return method.Expression(orm.Member(name).Of(parameters.Select(p => Cs.Id(p.Name)).ToArray())).End();
    }
}
