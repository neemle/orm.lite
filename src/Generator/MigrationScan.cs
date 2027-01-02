using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Generator;

internal sealed record MigrationScan(
    EquatableArray<string> Lossy,
    EquatableArray<string> Unknown,
    int ReversibleCount,
    bool Opaque)
{
    private static readonly HashSet<string> ReversibleNames = new(StringComparer.Ordinal)
    {
        "CreateTable", "AddColumn", "AddDecimalColumn", "AddJsonbColumn", "CreateIndex", "CreateUniqueIndex",
        "CreateIndexConcurrently", "CreateUniqueIndexConcurrently",
        "RenameColumn", "RenameTable", "CreateSequence", "AddForeignKey", "AddForeignKeyWithActions",
        "AddCompositeForeignKey",
        "AddUniqueConstraint", "AddCheckConstraint", "CreateView", "CreateViews",
    };

    private static readonly HashSet<string> LossyNames = new(StringComparer.Ordinal)
    {
        "DropTable", "DropColumn", "DropIndex", "DropForeignKey", "DropForeignKeyGuarded", "DropConstraint",
        "DropCheckConstraint",
        "DeleteData", "DeleteDataWhere", "DropView", "DropViews", "DropSequence", "DropTrigger", "DropFunction",
        "UpdateData",
    };

    private static readonly HashSet<string> UnknownNames = new(StringComparer.Ordinal)
    {
        "Raw", "InsertData", "InsertSelect", "ReplaceView", "AlterColumn",
    };

    // ORML-277, ORML-286: the members that can be guarded with ifNotExists, and the zero-based position of that argument.
    private static readonly Dictionary<string, int> GuardPositions = new(StringComparer.Ordinal)
    {
        ["AddForeignKeyWithActions"] = 7,
        ["AddCompositeForeignKey"] = 7,
        ["AddUniqueConstraint"] = 3,
        ["AddCheckConstraint"] = 3,
    };

    private static readonly HashSet<string> Helpers = new(StringComparer.Ordinal)
    {
        "ForeignKeyActionDdl", "LiveOnlyConversionDdl", "SoftDeleteColumnDdl",
    };

    internal static readonly MigrationScan OpaqueScan = new([], [], 0, true);

    internal static MigrationScan Of(INamedTypeSymbol type)
    {
        if (UpMethod(type) is not { } method) return OpaqueScan;
        var builder = method.ParameterList.Parameters[0].Identifier.ValueText;
        var opaque = method.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Any(i => i.Identifier.ValueText == builder
                && !(i.Parent is MemberAccessExpressionSyntax m && m.Expression == i));
        var tally = new Tally();
        foreach (var call in method.DescendantNodes().OfType<InvocationExpressionSyntax>().OrderBy(c => c.Span.End))
            tally.Add(call, builder);
        return new MigrationScan([.. tally.Lossy], [.. tally.Unknown], tally.Reversible, opaque);
    }

    private static MethodDeclarationSyntax? UpMethod(INamedTypeSymbol type)
    {
        var up = type.GetMembers("Up").OfType<IMethodSymbol>().FirstOrDefault(m =>
            m.IsOverride && m.Parameters.Length == 1
            && m.Parameters[0].Type.ToDisplayString() == "Neemle.OrmLite.MigrationBuilder");
        if (up?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not MethodDeclarationSyntax method
            || method.ParameterList.Parameters.Count != 1)
            return null;
        return method;
    }

    /// <summary>The calls on the migration builder, sorted into those with an automatic inverse and the rest.</summary>
    private sealed class Tally
    {
        public List<string> Lossy { get; } = new();

        public List<string> Unknown { get; } = new();

        public int Reversible { get; private set; }

        public void Add(InvocationExpressionSyntax call, string builder)
        {
            var name = (call.Expression as MemberAccessExpressionSyntax)?.Name.Identifier.ValueText;
            if (name is null || RootOf(call) != builder) return;
            if (name == "Add") AddHelper(call, name);
            else if (GuardPositions.TryGetValue(name, out var position) && IsGuarded(call, position)) Unknown.Add(name);
            else if (ReversibleNames.Contains(name)) Reversible++;
            else if (LossyNames.Contains(name)) Lossy.Add(name);
            else if (UnknownNames.Contains(name)) Unknown.Add(name);
        }

        // ORML-277, ORML-286, ORML-379: a guarded member (AddForeignKeyWithActions, AddCompositeForeignKey,
        // AddUniqueConstraint, AddCheckConstraint) is Unknown when its ifNotExists argument (named, or at the member's
        // position) is anything but the literal false: whether it adds the constraint is decided when it runs, so it
        // has no derived inverse.
        private static bool IsGuarded(InvocationExpressionSyntax call, int position)
        {
            var arguments = call.ArgumentList.Arguments;
            var named = arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == "ifNotExists");
            var written = named?.Expression ?? (arguments.Count > position && arguments[position].NameColon is null ? arguments[position].Expression : null);
            return written is not null && !written.IsKind(SyntaxKind.FalseLiteralExpression);
        }

        private void AddHelper(InvocationExpressionSyntax call, string name)
        {
            var arguments = call.ArgumentList.Arguments;
            if (arguments.Count == 1 && IsHelper(arguments[0].Expression)) Reversible++;
            else Unknown.Add(name);
        }
    }

    private static bool IsHelper(ExpressionSyntax expression) =>
        expression is InvocationExpressionSyntax
        {
            Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax owner },
        }
        && (Helpers.Contains(owner.Identifier.ValueText) || owner.Identifier.ValueText == "Shelf");

    private static string? RootOf(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case InvocationExpressionSyntax invocation:
                    expression = invocation.Expression;
                    break;
                case MemberAccessExpressionSyntax access:
                    expression = access.Expression;
                    break;
                case IdentifierNameSyntax identifier:
                    return identifier.Identifier.ValueText;
                default:
                    return null;
            }
        }
    }
}
