using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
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

    internal static IEnumerable<string> Members(Entity e, ImmutableArray<Entity> entities,
        IEnumerable<string> reservedNames)
    {
        var relations = SaveNavigationEmitter.All(e, entities).ToArray();
        var key = OrmGenerator.FirstKey(e)!;
        var binding = "new " + Runtime + "GraphSaveEntityBinding<" + e.Full + ", " + key.Cs + ">("
            + "Descriptor, Values, static e => e.@" + key.Name + ", Map, new " + Runtime
            + "GraphSaveRelationBinding<" + e.Full + ">[] { "
            + string.Join(", ", relations.Select(r => r.Binding)) + " })";
        yield return "internal static void RegisterSave() { " + Runtime
            + "GraphSaveModel.Register(" + binding + "); }";
        foreach (var member in SaveTokenEmitter.Members(e, relations, reservedNames)) yield return member;
    }

    internal static string Text(string value) => SymbolDisplay.FormatLiteral(value, true);
}
