using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// ORML-120/121: a graph save writes the key it is given and checks no row version, so it would hand a
/// database-generated key a caller value and let an outdated entity overwrite a newer row. Such an entity gets no graph
/// binding (the runtime refuses it with UnsupportedMapping before any transaction); this names the call at build time.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class GraphSaveWriteModelAnalyzer : DiagnosticAnalyzer
{
    private const string GraphSaveType = "Neemle.OrmLite.GraphSave";

    private static readonly DiagnosticDescriptor Unsupported = new DiagnosticDescriptor(
        id: "ORMLITE043",
        title: "A graph save of an entity with a database-generated key or a row version is not supported",
        messageFormat: "GraphSave.SaveAsync of '{0}' is not supported: '{1}' is {2}, and a graph save would {3}. "
            + "Save '{0}' with its generated InsertAsync or UpdateAsync.",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Unsupported);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(Check, OperationKind.Invocation);
    }

    private static void Check(OperationAnalysisContext context)
    {
        var method = ((IInvocationOperation)context.Operation).TargetMethod;
        if (method.Name != "SaveAsync" || method.ContainingType.ToDisplayString() != GraphSaveType) return;
        // The properties the mapping reads, inherited ones included (a mark on a base class property counts too).
        if (method.TypeArguments[0] is not INamedTypeSymbol entity) return;
        foreach (var property in SymbolFacts.PropertiesOf(entity))
        {
            var reason = Reason(property);
            if (reason is null) continue;
            context.ReportDiagnostic(Diagnostic.Create(Unsupported, context.Operation.Syntax.GetLocation(),
                entity.Name, property.Name, reason.Value.What, reason.Value.Effect));
            return;
        }
    }

    private static (string What, string Effect)? Reason(IPropertySymbol property)
    {
        foreach (var attribute in property.GetAttributes())
            switch ($"{attribute.AttributeClass}")
            {
                case "Neemle.OrmLite.DatabaseGeneratedAttribute":
                    return ("[DatabaseGenerated]", "write the key the entity carries instead of the one the database produces");
                case "Neemle.OrmLite.VersionAttribute":
                    return ("[Version]", "write without matching or advancing the row version");
            }
        return null;
    }
}
