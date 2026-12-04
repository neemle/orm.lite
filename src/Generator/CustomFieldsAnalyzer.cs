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
/// <para>
/// ORMLITE060 (ORML-311): a call of Db.CustomField&lt;T&gt; whose T is a compile-time type outside the nine comparable types
/// (one Nullable level unwrapped; a type parameter gets no diagnostic, the run-time refusal applies), or a call of
/// Db.CustomField, Db.CustomFieldHas or Db.CustomFieldContains whose name is a constant outside the name grammar.
/// </para>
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

    private static readonly DiagnosticDescriptor QueryMarker = new DiagnosticDescriptor(
        id: CustomFieldsBinding.QueryMarkerId,
        title: "A custom field query marker is used with a type or a name it cannot take",
        messageFormat: "'{0}' cannot be used as written: {1}",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(UnsupportedType, QueryMarker);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(Check, OperationKind.Invocation);
    }

    private static void Check(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        // The type must be the library's: a consumer type that reuses the full name Neemle.OrmLite.Db or IndexTerm is not it
        // (as BuilderCapabilities guards, ORMLITE016).
        var ours = method.ContainingAssembly?.Name == BuilderCapabilities.RuntimeAssembly;
        if (ours && method.ContainingType.OriginalDefinition.ToDisplayString() == "Neemle.OrmLite.Db")
        {
            CheckMarker(context, invocation);
            return;
        }
        if (ours && method.ContainingType.OriginalDefinition.ToDisplayString() == "Neemle.OrmLite.IndexTerm" && method.Name == "CustomFieldOf")
        {
            CheckIndexTerm(context, invocation);
            return;
        }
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

    // Db.CustomField<T>, CustomFieldHas and CustomFieldContains: the type and the constant name are known at build time.
    private static void CheckMarker(OperationAnalysisContext context, IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (method.Name is not ("CustomField" or "CustomFieldHas" or "CustomFieldContains")) return;
        CheckName(context, call, "Db." + method.Name);
        if (method.Name == "CustomField") CheckComparable(context, call, "Db." + method.Name);
    }

    // IndexTerm.CustomFieldOf<T> (ORML-312): the same type list and the same name grammar as the marker it indexes.
    private static void CheckIndexTerm(OperationAnalysisContext context, IInvocationOperation call)
    {
        CheckName(context, call, "IndexTerm.CustomFieldOf");
        CheckComparable(context, call, "IndexTerm.CustomFieldOf");
    }

    private static void CheckName(OperationAnalysisContext context, IInvocationOperation call, string shown)
    {
        if (call.Arguments.Length > 1
            && call.Arguments[1].Value.ConstantValue is { HasValue: true, Value: string name }
            && !CustomFieldsBinding.IsFieldName(name))
            context.ReportDiagnostic(Diagnostic.Create(
                QueryMarker, context.Operation.Syntax.GetLocation(), shown,
                "the custom field name '" + Cut(name) + "' is not valid: a name matches "
                + "[A-Za-z_][A-Za-z0-9_]{0,62} (ASCII letters, digits and underscores, not starting with a digit, at most "
                + "63 characters)."));
    }

    private static void CheckComparable(OperationAnalysisContext context, IInvocationOperation call, string shown)
    {
        var method = call.TargetMethod;
        if (method.TypeArguments.Length != 1 || method.TypeArguments[0] is ITypeParameterSymbol) return;
        var type = method.TypeArguments[0].WithNullableAnnotation(NullableAnnotation.None);
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            type = nullable.TypeArguments[0];
        var display = type.ToDisplayString();
        if (System.Array.IndexOf(CustomFieldsBinding.ComparableTypes, display) >= 0) return;
        context.ReportDiagnostic(Diagnostic.Create(
            QueryMarker, context.Operation.Syntax.GetLocation(), shown + "<" + display + ">",
            "'" + display + "' is not a type a custom field can be compared or ordered as. The comparable types are "
            + "string, bool, int, long, decimal, double, Guid, DateOnly and DateTimeOffset (and the nullable form of each)"
            + (shown.StartsWith("Db.", System.StringComparison.Ordinal)
                ? "; test a list with Db.CustomFieldContains and presence with Db.CustomFieldHas."
                : ".")));
    }

    // A constant name is shown cut short and without control characters: it is source text that reaches a message.
    private static string Cut(string name)
    {
        var cut = name.Length > 70 ? name.Substring(0, 70) + "..." : name;
        var chars = cut.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (char.IsControl(chars[i])) chars[i] = '?';
        return new string(chars);
    }
}
