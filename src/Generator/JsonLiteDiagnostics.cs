using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// ORMLITE062 (ORML-395): a compilation that has [JsonColumn] properties and no Neemle.JsonLite generator to write
/// their codecs. The package's build target sets the build property <c>OrmLiteJsonLiteGenerator</c> to "false" when no
/// Neemle.JsonLite analyzer is given to the compiler. NuGet hands that analyzer to every project that references
/// Neemle.OrmLite (it is a dependency of the package), also when the project excludes the analyzers of its own
/// reference to Neemle.JsonLite, so "false" means that something in the project removed it. The warning needs that
/// exact value: a compilation the package's targets did not run for (every in-process compile of the tests) has no
/// value and stays silent, and so does "true". It is reported once per compilation, at the first [JsonColumn]
/// property. A JsonLiteValue column has its codec in JsonLite's runtime assembly and is not counted.
/// </summary>
internal static class JsonLiteDiagnostics
{
    internal const string NotLoadedId = "ORMLITE062";

    private static readonly DiagnosticDescriptor NotLoaded = new(
        id: NotLoadedId,
        title: "Neemle.JsonLite's generator is not loaded, so a [JsonColumn] property has no codec",
        messageFormat: "{0}",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static void Report(SourceProductionContext spc, ImmutableArray<Entity> entities, string? generatorLoaded)
    {
        if (generatorLoaded != "false") return;
        var sites = entities.SelectMany(e => e.JsonSites.Select(s => (Entity: e, Site: s))).ToList();
        if (sites.Count == 0) return;
        var (entity, first) = sites[0];
        var message = MessageOf(entity.Type, first.Property, sites.Count - 1);
        spc.ReportDiagnostic(Diagnostic.Create(NotLoaded, first.Location, message));
    }

    private static string MessageOf(string type, string property, int others) =>
        "[JsonColumn] property '" + type + "." + property + "'"
        + (others == 0 ? "" : " and " + others + " other [JsonColumn] propert" + (others == 1 ? "y" : "ies"))
        + " will not be read or written: Neemle.JsonLite's generator is not loaded in this compilation (the build "
        + "found no Neemle.JsonLite analyzer), so no codec is generated and the first read or write throws "
        + "InvalidOperationException \"No json.lite codec is registered\". Make sure the compiler is given "
        + "Neemle.JsonLite's analyzer (nothing may remove it from the project's analyzers), or register the codecs by "
        + "hand before the first database call.";
}
