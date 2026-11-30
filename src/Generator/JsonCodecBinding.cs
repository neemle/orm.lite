using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The JSON codec a [JsonColumn] property is read and written through: the static class the OrmLiteJsonCodec build
/// property names, with a <c>string Write&lt;T&gt;(T value)</c> and a <c>T Read&lt;T&gt;(string json)</c>. Type is the name
/// the generated code calls, null when the property is unset or names no usable codec (Issue says why).
/// </summary>
internal sealed record JsonCodecBinding(string Name, string? Type, string? Issue)
{
    internal const string Property = "build_property.OrmLiteJsonCodec";

    internal const string AttributeName = "Neemle.OrmLite.JsonColumnAttribute";

    internal const string ReadKind = "JsonColumn";

    private static readonly DiagnosticDescriptor Missing = new DiagnosticDescriptor(
        id: "ORMLITE044",
        title: "A [JsonColumn] property needs a JSON codec binding",
        messageFormat: "'{0}.{1}' is marked [JsonColumn], but no JSON codec is bound. Set the build property "
            + "OrmLiteJsonCodec to the full name of a static class with string Write<T>(T value) and T Read<T>(string json). "
            + "Until then no row of '{0}' can be read or written.",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor Unusable = new DiagnosticDescriptor(
        id: "ORMLITE045",
        title: "The JSON codec binding must name a usable codec",
        messageFormat: "The build property OrmLiteJsonCodec names '{0}', which {1}. Name a static class with "
            + "string Write<T>(T value) and T Read<T>(string json); until then no entity with a [JsonColumn] property "
            + "can be read or written.",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static JsonCodecBinding Read(AnalyzerConfigOptionsProvider options, Compilation compilation)
    {
        var name = options.GlobalOptions.TryGetValue(Property, out var value) ? (value ?? "").Trim() : "";
        if (name.Length == 0) return new JsonCodecBinding(name, null, null);
        var issue = IssueOf(compilation.GetTypeByMetadataName(name), compilation);
        return issue is null
            ? new JsonCodecBinding(name, compilation.GetTypeByMetadataName(name)!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), null)
            : new JsonCodecBinding(name, null, issue);
    }

    private static string? IssueOf(INamedTypeSymbol? type, Compilation compilation)
    {
        if (type is null) return "is not one type this project can see (it is missing, or more than one assembly defines it)";
        if (!compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
            return "is not accessible from this assembly";
        if (type.IsGenericType) return "is generic, and a codec is a non-generic static class";
        if (!type.GetMembers("Write").OfType<IMethodSymbol>().Any(IsWrite))
            return "has no accessible static string Write<T>(T value)";
        return type.GetMembers("Read").OfType<IMethodSymbol>().Any(IsRead)
            ? null
            : "has no accessible static T Read<T>(string json)";

        bool IsWrite(IMethodSymbol m) => Generic(m) && m.ReturnType.SpecialType == SpecialType.System_String
            && SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, m.TypeParameters[0]);

        bool IsRead(IMethodSymbol m) => Generic(m) && m.Parameters[0].Type.SpecialType == SpecialType.System_String
            && SymbolEqualityComparer.Default.Equals(m.ReturnType, m.TypeParameters[0]);

        bool Generic(IMethodSymbol m) => m.IsStatic && m.TypeParameters.Length == 1 && m.Parameters.Length == 1
            && m.Parameters[0].RefKind == RefKind.None && compilation.IsSymbolAccessibleWithin(m, compilation.Assembly);
    }

    /// <summary>The type argument of the codec calls of a [JsonColumn] property: its type, a nullable value type unwrapped.</summary>
    internal static ITypeSymbol TypeArgument(ITypeSymbol type) =>
        type is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type.WithNullableAnnotation(NullableAnnotation.None);

    /// <summary>Every [JsonColumn] property gets the codec it is read and written through.</summary>
    internal static ImmutableArray<Entity> Bind(ImmutableArray<Entity> entities, JsonCodecBinding binding) =>
        entities.Select(e => e.Props.Any(IsJson)
            ? e with { Props = e.Props.Select(p => IsJson(p) ? p with { Codec = binding.Type } : p).ToImmutableArray() }
            : e).ToImmutableArray();

    internal static bool IsJson(Prop p) => p.Read == ReadKind;

    /// <summary>A [JsonColumn] property of the entity has no usable codec, so its Map and Values throw.</summary>
    internal static bool Unbound(Entity e) => e.Props.Any(p => IsJson(p) && p.Codec is null);

    internal static void Report(SourceProductionContext spc, ImmutableArray<Entity> entities, JsonCodecBinding binding)
    {
        var marked = entities.Where(e => e.Props.Any(IsJson)).ToList();
        if (marked.Count == 0) return;
        if (binding.Issue is not null)
        {
            spc.ReportDiagnostic(Diagnostic.Create(Unusable, Location.None, binding.Name, binding.Issue));
            return;
        }
        if (binding.Type is not null) return;
        // A single-table root carries its variants' own columns too; each is reported once, by the variant declaring it.
        foreach (var e in marked)
            foreach (var p in e.Props.Where(p => IsJson(p) && p.Variant is null))
                spc.ReportDiagnostic(Diagnostic.Create(Missing, e.Location, e.Type, p.Name));
    }
}
