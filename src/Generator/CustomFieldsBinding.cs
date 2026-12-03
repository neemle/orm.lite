using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;
using MappingIssue = Neemle.OrmLite.Generator.OrmGenerator.MappingIssue;
using static Neemle.OrmLite.Generator.SymbolFacts;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// What the generator knows about a property of the ORM type <c>CustomFields</c> (ORML-310): it is recognised by its
/// type (like Jsonb), maps to one NOT NULL column of the Json column type that holds the bag's JSON object, is read
/// through <c>CustomFields.FromStorage</c> and written as <c>CustomFields.Document</c>, and registers its writer in the
/// descriptor so that Set and a Row take a bag. An entity has at most one (ORMLITE057); a view, a calculated or
/// [NotAColumn] property, [JsonColumn] or [Embedded], a nullable type, the key (by [Key], by an external mapping's
/// Key = true or by the name Id), a static property or a member the mapping cannot reach is refused (ORMLITE058); a
/// single-table variant declaring one is ORMLITE055 (SingleTableReader). The unsupported value type of a call is
/// ORMLITE059 (CustomFieldsAnalyzer).
/// </summary>
internal static class CustomFieldsBinding
{
    internal const string TypeName = "Neemle.OrmLite.CustomFields";

    internal const string ReadKind = "CustomFields";

    internal const string DuplicateId = "ORMLITE057";

    internal const string MisplacedId = "ORMLITE058";

    internal const string UnsupportedTypeId = "ORMLITE059";

    internal const string QueryMarkerId = "ORMLITE060";

    /// <summary>
    /// The value types of a custom field, as the runtime lists them (CustomFieldValues); a test pins the two lists
    /// equal.
    /// </summary>
    internal static readonly string[] ValueTypes =
    [
        "string", "bool", "int", "long", "decimal", "double", "System.Guid", "System.DateOnly",
        "System.DateTimeOffset", "System.Collections.Generic.IReadOnlyList<string>", "Neemle.JsonLite.JsonLiteValue",
    ];

    /// <summary>
    /// The types a custom field can be compared and ordered as (ORML-311), as the compiler displays them, one Nullable level
    /// unwrapped; the runtime lists the same nine (CustomFieldKinds) and a test pins the two lists equal.
    /// </summary>
    internal static readonly string[] ComparableTypes =
    [
        "string", "bool", "int", "long", "decimal", "double", "System.Guid", "System.DateOnly", "System.DateTimeOffset",
    ];

    /// <summary>The grammar of a custom field name, [A-Za-z_][A-Za-z0-9_]{0,62}, as the runtime holds it.</summary>
    internal static bool IsFieldName(string name)
    {
        if (name.Length is 0 or > 63) return false;
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            var letter = c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_';
            if (!letter && !(i > 0 && c is >= '0' and <= '9')) return false;
        }
        return true;
    }

    /// <summary>The column shape: read kind, column type, C# type.</summary>
    internal static (string read, string type, string cs) Shape => (ReadKind, "Json", "global::" + TypeName);

    internal static bool IsType(ITypeSymbol type) =>
        type.WithNullableAnnotation(NullableAnnotation.None)
            is INamedTypeSymbol { Name: "CustomFields", TypeKind: TypeKind.Class } named
        && named.ToDisplayString() == TypeName;

    internal static bool IsCustom(Prop p) => p.Read == ReadKind;

    /// <summary>Reads one CustomFields property: a column, or one ORMLITE058 and no column.</summary>
    internal static void Visit(EntityScan scan, IPropertySymbol m)
    {
        if (Misplacement(scan, m) is { } why)
        {
            scan.MappingIssues.Add(new MappingIssue(MisplacedId,
                "The CustomFields property '" + scan.Type.Name + "." + m.Name + "' cannot be mapped: " + why
                + ". A CustomFields property is the one hidden JSON column of a table entity that holds the entity's "
                + "custom fields: declare it as a public, non-nullable property with a getter and a setter, with no "
                + "other mapping attribute, on a [Table] class or a [SingleTable] root.",
                LocationOf(m)));
            return;
        }
        scan.AddCustomFieldsColumn(m);
    }

    private static string? Misplacement(EntityScan scan, IPropertySymbol m)
    {
        if (scan.View) return "a view has no table to hold it";
        if (HasAttr(m, "Neemle.OrmLite.CalculatedLowerAttribute"))
            return "it is marked [CalculatedLower], and a calculated field is read, never written";
        if (HasAttr(m, "Neemle.OrmLite.NotAColumnAttribute"))
            return "it is marked [NotAColumn], so its fields would never be saved";
        if (HasAttr(m, JsonCodecBinding.AttributeName))
            return "it is also [JsonColumn]; CustomFields is itself the hidden JSON column, so keep it without the "
                + "attribute";
        if (HasAttr(m, EmbeddedReader.Attribute))
            return "it is also [Embedded]; CustomFields is one column, not an object of columns";
        if (scan.KeyOf(m).IsKey)
            return "it is the key of the entity (a [Key], an external mapping's Key = true or a property named Id), "
                + "and a JSON object is no key";
        if (IsNullable(m))
            return "it is declared nullable, and the column is NOT NULL (an entity always has a bag, empty at first)";
        if (m.IsStatic) return "it is static, so it belongs to the type and no row would hold its fields";
        if (!AccessRules.IsMappable(m))
            return "it is not a public property with a getter and a setter, so the bag would be neither read nor saved";
        return null;
    }

    /// <summary>
    /// The refusal of a second CustomFields property of one entity, declared or inherited, naming every one. A variant
    /// of a single-table family is judged by its root (ORMLITE055), so it adds none here.
    /// </summary>
    internal static ImmutableArray<MappingIssue> WithDuplicates(EntityScan scan, ImmutableArray<MappingIssue> issues)
    {
        var all = scan.Props.Where(IsCustom).Select(p => p.Name).ToList();
        if (all.Count < 2 || HasAttr(scan.Type, "Neemle.OrmLite.VariantAttribute")) return issues;
        return issues.Add(new MappingIssue(DuplicateId,
            "Entity '" + scan.Type.Name + "' declares more than one CustomFields property (" + string.Join(", ", all)
            + "). An entity has one hidden JSON column for its custom fields: keep one and remove the others (give "
            + "another kind of document a [JsonColumn] of its own type).",
            LocationOf(scan.Type)));
    }
}
