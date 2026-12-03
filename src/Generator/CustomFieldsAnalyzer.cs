using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// ORMLITE059 (ORML-310): a call of Get, TryGet or Set of a CustomFields bag, or of SetCustomField of a query, whose
/// value type is a compile-time type outside the eleven custom field value types is named at build time. A type
/// parameter gets no diagnostic (the runtime refuses an unsupported type with a CustomFieldException), and a nullable
/// value type, a List or an array is outside the list: the value is typed as one of the eleven, a list as
/// IReadOnlyList&lt;string&gt;.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CustomFieldsAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor UnsupportedType = new DiagnosticDescriptor(
        id: CustomFieldsBinding.UnsupportedTypeId,
        title: "A custom field is read or written as a type that is not one of its value types",
        messageFormat: "'{0}' is called with the type '{1}', which is not a custom field value type. A custom field "
            + "holds a string, bool, int, long, decimal, double, Guid, DateOnly, DateTimeOffset, "
            + "IReadOnlyList<string> or JsonLiteValue (no nullable value type; type a list as IReadOnlyList<string>, "
            + "for example Set<IReadOnlyList<string>>).",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(UnsupportedType);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(Check, OperationKind.Invocation);
    }

    private static void Check(OperationAnalysisContext context)
    {
        var method = ((IInvocationOperation)context.Operation).TargetMethod;
        if (method.TypeArguments.Length != 1 || method.TypeArguments[0] is ITypeParameterSymbol) return;
        var owner = method.ContainingType.OriginalDefinition.ToDisplayString();
        var named = (owner == CustomFieldsBinding.TypeName && method.Name is "Get" or "TryGet" or "Set")
            || (owner == "Neemle.OrmLite.Query<T>" && method.Name == "SetCustomField");
        if (!named) return;
        var type = method.TypeArguments[0].WithNullableAnnotation(NullableAnnotation.None).ToDisplayString();
        if (System.Array.IndexOf(CustomFieldsBinding.ValueTypes, type) >= 0) return;
        context.ReportDiagnostic(Diagnostic.Create(
            UnsupportedType, context.Operation.Syntax.GetLocation(),
            method.ContainingType.Name + "." + method.Name, type));
    }
}
