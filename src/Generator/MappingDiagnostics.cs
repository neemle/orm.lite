using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using MappingIssue = Neemle.OrmLite.Generator.OrmGenerator.MappingIssue;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Reports the errors of the mapping shapes: embedded value objects (ORMLITE050, ORMLITE051), single-table families
/// (ORMLITE052) and external mappings (ORMLITE053). Each issue carries its full sentence.
/// </summary>
internal static class MappingDiagnostics
{
    private static readonly Dictionary<string, DiagnosticDescriptor> Descriptors = new()
    {
        [EmbeddedReader.ShapeId] =
            Error(EmbeddedReader.ShapeId, "An embedded property must hold a buildable class of scalar leaves"),
        [EmbeddedReader.CollisionId] =
            Error(EmbeddedReader.CollisionId, "Two mapped properties must not share a column"),
        [EmbeddedReader.LeafIndexId] =
            Error(EmbeddedReader.LeafIndexId, "An [Index] on an embedded class's property is not read"),
        [SingleTableReader.UnsupportedId] =
            Error(SingleTableReader.UnsupportedId, "A single-table family takes no soft delete, foreign key or one-to-one, "
                + "and its root alone maps keys, indexes, links, calculated fields, custom fields and its own members"),
        [SingleTableReader.Id] =
            Error(SingleTableReader.Id, "A single-table family must be a closed, unambiguous hierarchy"),
        [JsonCodecBinding.ScalarId] =
            Error(JsonCodecBinding.ScalarId, "A [JsonColumn] property must hold a JSON document (record, class, struct, list, dictionary, enum, JsonLiteValue), not a plain scalar"),
        [CustomFieldsBinding.DuplicateId] =
            Error(CustomFieldsBinding.DuplicateId, "An entity has at most one CustomFields property"),
        [CustomFieldsBinding.MisplacedId] =
            Error(CustomFieldsBinding.MisplacedId, "A CustomFields property must be one public, non-nullable column of a table entity"),
        [ExternalMappingReader.Id] =
            Error(ExternalMappingReader.Id, "An external mapping must name one reachable model and its members once"),
    };

    internal static void Report(SourceProductionContext spc, ImmutableArray<Entity> entities)
    {
        foreach (var e in entities) Report(spc, e.MappingIssues);
    }

    internal static void Report(SourceProductionContext spc, IEnumerable<MappingIssue> issues)
    {
        foreach (var issue in issues)
            spc.ReportDiagnostic(Diagnostic.Create(Descriptors[issue.Id], issue.Location, issue.Message));
    }

    private static DiagnosticDescriptor Error(string id, string title) =>
        new(id, title, "{0}", "OrmLite", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
