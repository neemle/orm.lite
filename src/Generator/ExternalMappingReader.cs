using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Composed = Neemle.OrmLite.Generator.OrmGenerator.Composed;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using ExternalColumn = Neemle.OrmLite.Generator.OrmGenerator.ExternalColumn;
using ExternalMarker = Neemle.OrmLite.Generator.OrmGenerator.ExternalMarker;
using ExternalShape = Neemle.OrmLite.Generator.OrmGenerator.ExternalShape;
using MappingIssue = Neemle.OrmLite.Generator.OrmGenerator.MappingIssue;
using static Neemle.OrmLite.Generator.SymbolFacts;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Reads [ExternalMapping(typeof(Model), table)] markers with their [ExternalColumn] attributes into the same entity
/// model an attributed [Table] class produces, so the model itself stays untouched and every emitter works unchanged. A model
/// the generated code cannot reach or cannot build unambiguously, a marker named like a member it receives, a column
/// naming no mappable property, two properties on one column (ignoring case), a model mapped twice and a model that also
/// carries an ORM attribute of its own ([Table], [Index], [SoftDelete] and any other) are errors (ORMLITE053); the latter
/// two name every location and emit no second repository.
/// </summary>
internal static class ExternalMappingReader
{
    internal const string Id = "ORMLITE053";

    private const string MarkerAttribute = "Neemle.OrmLite.ExternalMappingAttribute";

    private const string ColumnAttribute = "Neemle.OrmLite.ExternalColumnAttribute";

    private static readonly Func<AttributeData, bool> OrmAttribute = IsOrmAttribute;

    internal sealed record Mapping(Entity? Entity, string Model, Location Marker, string? Attributed,
        EquatableArray<MappingIssue> Issues);

    internal static IncrementalValueProvider<Composed> Mappings(IncrementalGeneratorInitializationContext context) =>
        context.SyntaxProvider.ForAttributeWithMetadataName(MarkerAttribute,
                static (n, _) => n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                static (ctx, _) => Read((INamedTypeSymbol)ctx.TargetSymbol, ctx.SemanticModel.Compilation))
            .Collect().Select(static (all, _) => Compose(all));

    private static Mapping Read(INamedTypeSymbol marker, Compilation compilation)
    {
        var args = FirstAttr(marker, MarkerAttribute)!.ConstructorArguments;
        var at = LocationOf(marker);
        if (args[0].Value is not INamedTypeSymbol model)
            return new Mapping(null, "", at, null,
                [Issue(at, "[ExternalMapping] on '" + marker.Name + "' names no model type")]);
        var name = model.ToDisplayString();
        var columns = AttrsOf(marker, ColumnAttribute).Select(a => new ExternalColumn(
            a.ConstructorArguments[0].Value as string ?? "", a.ConstructorArguments[1].Value as string ?? "",
            NamedBool(a, "Key"))).ToImmutableArray();
        var table = args[1].Value as string ?? "";
        var issues = MemberIssues(model, columns, at).ToList();
        if (!marker.IsStatic || marker.ContainingType is not null || marker.Arity > 0 || !IsPartial(marker)
            || marker.IsFileLocal)
            issues.Add(Issue(at, "[ExternalMapping] goes on a top-level, non-generic, non-file-local static partial class, "
                + "which receives the generated repository members; '" + marker.Name + "' is not one"));
        if (ExternalMarkerEmitter.MemberNames.Contains(marker.Name))
            issues.Add(Issue(at, "marker class '" + marker.Name + "' has the name of a member the generator declares on "
                + "it, and a member cannot be named like its class; rename the marker"));
        if (table.Length == 0 || columns.Any(c => c.Column.Length == 0))
            issues.Add(Issue(at, "[ExternalMapping] on '" + marker.Name + "' needs a table name and a column name for "
                + "every [ExternalColumn]"));
        if (!compilation.IsSymbolAccessibleWithin(model, compilation.Assembly))
            issues.Add(Issue(at, "model '" + name + "' is not accessible from this assembly, so the generated code "
                + "cannot name it; make it public (or internal in this assembly)"));
        else if (Buildability.Ambiguous(model, AccessRules.Reaches(model, compilation.Assembly)))
            issues.Add(Issue(at, "'" + name + "' has " + Buildability.AmbiguousText + " and none is parameterless, so "
                + "the generated code cannot choose one; declare a parameterless constructor, or keep one constructor "
                + "whose parameters are all optional"));
        else if (Buildability.BoundConstructor(model) is not null
                 && Buildability.BoundConstructor(model, AccessRules.Reaches(model, compilation.Assembly)) is null)
            issues.Add(Issue(at, "the parameterless constructor of '" + name + "' is not accessible from this "
                + "assembly, so the generated code cannot build it from a row"));
        var attributed = model.GetAttributes().FirstOrDefault(OrmAttribute);
        var entity = issues.Count == 0
            ? EntityReader.ReadEntity(model, false, new ExternalShape(table, columns), compilation.Assembly)
                with { Location = at, Marker = new ExternalMarker(NamespaceOf(marker), marker.Name) }
            : null;
        var clashes = entity is null ? new List<MappingIssue>() : ColumnClashes.DuplicateColumns(entity.Props)
            .Select(c => Issue(at, "'" + model.Name + "' maps column '" + c.Key + "' more than once ("
                + string.Join(", ", c.Select(p => p.Name)) + "); give each [ExternalColumn] a column of its own "
                + "(names are compared ignoring case)"))
            .ToList();
        issues.AddRange(clashes);
        return new Mapping(clashes.Count == 0 ? entity : null, FullNameOf(model),
            at, attributed is null ? null : Where(LocationOf(model)), issues.ToImmutableArray());
    }

    private static IEnumerable<MappingIssue> MemberIssues(
        INamedTypeSymbol model, ImmutableArray<ExternalColumn> columns, Location at)
    {
        var properties = PropertiesOf(model);
        foreach (var column in columns)
        {
            var property = properties.FirstOrDefault(p => p.Name == column.Property);
            if (property is null || !AccessRules.IsMappable(property))
                yield return Issue(at, "[ExternalColumn(\"" + column.Property + "\")] names no public property of '"
                    + model.Name + "' with a get and a set or init accessor");
        }
        foreach (var twice in columns.GroupBy(c => c.Property).Where(g => g.Count() > 1))
            yield return Issue(at, "'" + model.Name + "." + twice.Key + "' has more than one [ExternalColumn]");
        foreach (var property in properties)
            foreach (var attribute in EffectiveAttrs(property).Where(OrmAttribute))
                yield return Issue(at, "'" + model.Name + "." + property.Name + "' carries ["
                    + attribute.AttributeClass!.Name.Replace("Attribute", "") + "], an ORM attribute, at "
                    + Where(LocationOf(property)) + "; a model mapped by [ExternalMapping] "
                    + "is mapped there alone, so remove the attribute and map the property with [ExternalColumn] or "
                    + "leave it out");
    }

    internal static Composed Compose(ImmutableArray<Mapping> all)
    {
        var entities = new List<Entity>();
        var issues = all.SelectMany(m => m.Issues).ToList();
        foreach (var group in all.Where(m => m.Model.Length > 0).GroupBy(m => m.Model, StringComparer.Ordinal))
        {
            var markers = group.OrderBy(m => Where(m.Marker), StringComparer.Ordinal).ToList();
            var places = string.Join(", ", markers.Select(m => Where(m.Marker)));
            if (markers.Count > 1)
                issues.AddRange(markers.Select(m => Issue(m.Marker, "model '" + group.Key + "' is mapped by more than "
                    + "one [ExternalMapping] (" + places + "); keep exactly one")));
            else if (markers[0].Attributed is { } declared)
                issues.Add(Issue(markers[0].Marker, "model '" + group.Key + "' is declared with ORM attributes at "
                    + declared + " and mapped by [ExternalMapping] at " + places + "; map it one way only"));
            else if (markers[0].Entity is { } entity) entities.Add(entity);
        }
        return new Composed(entities.ToImmutableArray(), issues.ToImmutableArray());
    }

    private static bool IsPartial(INamedTypeSymbol marker) => marker.DeclaringSyntaxReferences.All(r =>
        ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)r.GetSyntax()).Modifiers
            .Any(m => m.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PartialKeyword)));

    private static string NamespaceOf(INamedTypeSymbol marker) =>
        marker.ContainingNamespace.IsGlobalNamespace ? "" : marker.ContainingNamespace.ToDisplayString();

    private static string Where(Location location)
    {
        var span = location.GetLineSpan();
        return System.IO.Path.GetFileName(span.Path) + "(" + (span.StartLinePosition.Line + 1) + ","
            + (span.StartLinePosition.Character + 1) + ")";
    }

    private static MappingIssue Issue(Location at, string message) => new(Id, message + ".", at);
}
