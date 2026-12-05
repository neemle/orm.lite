using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Neemle.OrmLite.Generator;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CapabilityAnalyzer : DiagnosticAnalyzer
{
    internal const string AttributeName = "Neemle.OrmLite.RequiresCapabilityAttribute";

    private static readonly DiagnosticDescriptor MemberNeedsCapability = new DiagnosticDescriptor(
        id: "ORMLITE016",
        title: "A query member needs a capability that a provider of the project does not support",
        messageFormat:
            "'{0}' needs the {1} capability; provider '{2}' does not support it. {3}.",
        category: "OrmLite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(MemberNeedsCapability);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var providers = CapabilityManifest.Read(
                start.Options.AnalyzerConfigOptionsProvider, start.Options.AdditionalFiles, start.CancellationToken);
            var checkable = providers.Providers
                .Select(providers.Find).Where(m => m is not null).Select(m => m!).ToImmutableArray();
            if (checkable.IsEmpty) return;
            // A member is reached by a call or by naming it as a method group (a delegate conversion); a delegate that
            // was made that way reports at the conversion only, because its own Invoke is not a library member.
            start.RegisterOperationAction(
                operation => Check(operation, checkable), OperationKind.Invocation, OperationKind.MethodReference);
        });
    }

    private static void Check(OperationAnalysisContext context, ImmutableArray<ProviderManifest> providers)
    {
        var call = context.Operation as IInvocationOperation;
        var named = call?.TargetMethod ?? ((IMethodReferenceOperation)context.Operation).Method;
        var method = named.OriginalDefinition;
        foreach (var capability in NeedsOf(named, method, call))
            foreach (var provider in providers.Where(p => CapabilityManifest.Refuses(p, capability)))
                context.ReportDiagnostic(Diagnostic.Create(
                    MemberNeedsCapability, context.Operation.Syntax.GetLocation(),
                    method.ContainingType.Name + "." + method.Name, capability, provider.Provider,
                    BuilderCapabilities.Remedy(capability, provider.Provider, method)));
    }

    private static IEnumerable<string> NeedsOf(IMethodSymbol named, IMethodSymbol method, IInvocationOperation? call) =>
        method.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == AttributeName)
            .Select(CapabilityName)
            .OfType<string>()
            .Concat(BuilderCapabilities.Of(named, call))
            .Distinct(StringComparer.Ordinal);

    private static string? CapabilityName(AttributeData attribute)
    {
        if (attribute.ConstructorArguments.Length != 1) return null;
        var argument = attribute.ConstructorArguments[0];
        return argument.Type?.GetMembers().OfType<IFieldSymbol>()
            .FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, argument.Value))?.Name;
    }
}
