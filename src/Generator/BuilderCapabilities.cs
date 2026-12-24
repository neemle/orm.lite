using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The capabilities that migration members need, for ORMLITE016. [RequiresCapability] cannot say what a call needs
/// when the need depends on an argument (AddColumn with ColumnType.Decimal, a materialized view definition), and the
/// runtime types that carry the migration surface are shared with other changes, so the list lives here, next to the
/// analyzer that reads it. It mirrors what the nodes of those members ask the provider for when they are rendered
/// (Node.Requires), so a member listed here is refused at build time for exactly the providers that would refuse it at
/// run time, for what the build can see: a need that depends on an argument is read from the call and only where the
/// argument is written in a form the build can read (see MaterializedNeeds). DropView and DropViews need nothing of
/// their own, so they are not listed; a materialized definition is the one need they can have.
/// </summary>
internal static class BuilderCapabilities
{
    private const string Lite = "Neemle.OrmLite.";

    internal const string RuntimeAssembly = "Neemle.OrmLite.Runtime";

    private const string TypeParameter = "type";

    private const string OrderParameter = "order";

    private const string IfNotExistsParameter = "ifNotExists";

    private static readonly Dictionary<string, string[]> Members = new(StringComparer.Ordinal)
    {
        [Lite + "MigrationBuilder.DropForeignKey"] = ["AlterConstraint"],
        [Lite + "MigrationBuilder.DropForeignKeyGuarded"] = ["AlterConstraint"],
        [Lite + "MigrationBuilder.DropConstraint"] = ["AlterConstraint"],
        [Lite + "MigrationBuilder.DropCheckConstraint"] = ["AlterConstraint"],
        [Lite + "MigrationBuilder.CreateView"] = ["ObjectMarker"],
        [Lite + "MigrationBuilder.ReplaceView"] = ["ObjectMarker"],
        [Lite + "MigrationBuilder.CreateViews"] = ["ObjectMarker"],
        [Lite + "MigrationBuilder.SetTableComment"] = ["ObjectComment"],
        [Lite + "MigrationBuilder.SetColumnComment"] = ["ObjectComment"],
        [Lite + "MigrationBuilder.DropFunction"] = ["StoredFunction"],
        [Lite + "MigrationBuilder.AddDecimalColumn"] = ["ExactDecimal"],
        [Lite + "MigrationBuilder.AddJsonbColumn"] = ["JsonDocument"],
        [Lite + "MigrationBuilder.CreateSequence"] = ["Sequence"],
        [Lite + "MigrationBuilder.DropSequence"] = ["Sequence"],
        [Lite + "MigrationBuilder.AlterColumn"] = ["AlterColumn"],
        [Lite + "MigrationBuilder.CreateIndexConcurrently"] = ["OnlineIndex"],
        [Lite + "MigrationBuilder.CreateUniqueIndexConcurrently"] = ["OnlineIndex"],
        [Lite + "LiveOnlyConversionDdl.Up"] = ["PartialIndex", "AlterConstraint", "ObjectMarker"],
        [Lite + "LiveOnlyConversionDdl.Down"] = ["PartialIndex", "AlterConstraint", "ObjectMarker"],
        [Lite + "ForeignKeyActionDdl.Up"] = ["AlterConstraint"],
        [Lite + "ForeignKeyActionDdl.Down"] = ["AlterConstraint"],
        [Lite + "SoftDeleteColumnDdl.Up"] = ["ObjectMarker"],
        [Lite + "SoftDeleteColumnDdl.Down"] = ["ObjectMarker"],
        [Lite + "IndexTerm.NullsFirst"] = ["IndexNullsOrdering"],
        [Lite + "IndexTerm.NullsLast"] = ["IndexNullsOrdering"],
        [Lite + "IndexTerm.Collate"] = ["IndexCollation"],
        [Lite + "IndexTerm.LowerOf"] = ["IndexExpression"],
        [Lite + "ColumnValue.Decimal"] = ["ExactDecimal"],
        [Lite + "ColumnValue.JsonKeyValue"] = ["JsonDocument"],
        [Lite + "ColumnValue.NewUuid"] = ["GeneratedUuid"],
    };

    // The capabilities whose members have no sibling: no other member of the library does what they do, so a project
    // that names a provider without the capability cannot reach the same end by calling another member. ORMLITE016 does
    // not advise "use another member" for these (Remedy). A capability is left out when a member needing it has an
    // alternative (the unfiltered CreateIndex for PartialIndex, another ColumnType for ExactDecimal, a plain term for
    // IndexExpression, a call without a constant ifNotExists for CatalogGuard) and for every capability that only a
    // [RequiresCapability] member needs (those of Db, Query, CteQueries, Grouping, UnitOfWork, AdvisorySessionLocks).
    // AlterConstraint is listed because the drops and the foreign key action change have no alternative, and the guard
    // advice is true for the adds as well. MaterializedView is listed because no member makes a materialized view
    // other than the one that was called, and a plain view is a different object.
    private static readonly HashSet<string> WithoutSibling = new(StringComparer.Ordinal)
    {
        "ObjectComment", "StoredFunction", "ObjectMarker", "Sequence", "AlterColumn", "AlterConstraint",
        "MaterializedView",
    };

    // Members that no other member can stand in for although a capability they need is one that another member can
    // (PartialIndex has the unfiltered CreateIndex, but nothing replaces the live-only conversion). The remedy follows
    // the member as well as the capability.
    private static readonly HashSet<string> MembersWithoutSibling = new(StringComparer.Ordinal)
    {
        Lite + "LiveOnlyConversionDdl.Up", Lite + "LiveOnlyConversionDdl.Down",
    };

    private static readonly Dictionary<string, string[]> Nodes = new(StringComparer.Ordinal)
    {
        ["CreateSequence"] = ["Sequence"],
        ["DropSequence"] = ["Sequence"],
        ["DropFunction"] = ["StoredFunction"],
        ["SetComment"] = ["ObjectComment"],
        ["AlterColumn"] = ["AlterColumn"],
        ["AddForeignKey"] = ["AlterConstraint"],
        ["DropForeignKey"] = ["AlterConstraint"],
        ["DropConstraint"] = ["AlterConstraint"],
        ["AddConstraint"] = ["AlterConstraint"],
        ["ConvertForeignKeyAction"] = ["AlterConstraint"],
        ["CreateView"] = ["ObjectMarker"],
        ["SoftDeleteColumn"] = ["ObjectMarker"],
        ["ConvertToLiveOnlyIndex"] = ["PartialIndex", "AlterConstraint", "ObjectMarker"],
        ["SessionLock"] = ["SessionLock"],
        ["ReconcileIndex"] = ["CatalogGuard"],
        ["ReconcileIndexes"] = ["CatalogGuard"],
    };

    private static readonly Dictionary<string, string> ColumnTypes = new(StringComparer.Ordinal)
    {
        ["Json"] = "JsonDocument",
        ["Decimal"] = "ExactDecimal",
    };

    // The remedy of ORMLITE016 for a capability, without its period (the message format adds it): another member where
    // there is one, otherwise the two ways out that remain (the provider leaves OrmLiteProviders, or the call is
    // guarded at run time and the diagnostic is suppressed around it, as docs/migrations.md shows).
    internal static string Remedy(string capability, string provider, IMethodSymbol method) =>
        WithoutSibling.Contains(capability) || IsMemberWithoutSibling(method.OriginalDefinition)
            ? GuardRemedy(provider)
            : $"Use another member or take '{provider}' out of OrmLiteProviders";

    internal static string GuardRemedy(string provider) =>
        $"Take '{provider}' out of OrmLiteProviders, "
            + "or guard the call for that provider and suppress ORMLITE016 around it";

    internal static (IObjectCreationOperation Creation, string[] Needs)? AddedNode(IInvocationOperation call)
    {
        var method = call.TargetMethod.OriginalDefinition;
        if (!IsRuntime(method) || KeyOf(method) != Lite + "MigrationBuilder.Add" || call.Arguments is not [var added])
            return null;
        return BehindUpcasts(added.Value) is IObjectCreationOperation { Type: INamedTypeSymbol type } creation
            && IsRuntimeNode(type) && Nodes.TryGetValue(type.Name, out var needs)
                ? (creation, needs)
                : null;
    }

    private static IOperation BehindUpcasts(IOperation operation)
    {
        while (operation is IConversionOperation conversion && IsSameOrBase(conversion.Type, conversion.Operand.Type))
            operation = conversion.Operand;
        return operation;
    }

    private static bool IsSameOrBase(ITypeSymbol? target, ITypeSymbol? source)
    {
        while (source is not null && !SymbolEqualityComparer.Default.Equals(source, target)) source = source.BaseType;
        return source is not null;
    }

    private static bool IsRuntimeNode(INamedTypeSymbol type) =>
        type.ContainingType is null && type.ContainingAssembly?.Name == RuntimeAssembly
        && type.ContainingNamespace?.ToDisplayString() == Lite + "Nodes";

    // The member is the library's (a type of the consumer that reuses the name is not) and is listed above.
    private static bool IsMemberWithoutSibling(IMethodSymbol definition) =>
        IsRuntime(definition) && MembersWithoutSibling.Contains(KeyOf(definition));

    private static string KeyOf(IMethodSymbol definition) =>
        definition.ContainingType.ToDisplayString() + "." + definition.Name;

    // The capabilities a member needs. method is the member as a call or a method group names it (a constructed
    // generic member keeps its type arguments there). call is the invocation when the member is called and null when
    // it is only named (a method group converted to a delegate): a method group cannot show the arguments of the call
    // it will take part in, so a need that depends on an argument (an AddColumn type, a constant ifNotExists, a JSON
    // key order) is read from the call and left out without one, and the member's argument-independent needs remain.
    internal static IEnumerable<string> Of(IMethodSymbol method, IInvocationOperation? call)
    {
        var definition = method.OriginalDefinition;
        // A member of a type of the consumer that reuses a library name is not the library's: every member here belongs
        // to the runtime assembly (the attribute-marked members are read in CapabilityAnalyzer, by attribute).
        if (!IsRuntime(definition)) return [];
        var key = KeyOf(definition);
        if (key == Lite + "MigrationBuilder.DropViews") return MaterializedNeeds(call);
        if (Members.TryGetValue(key, out var needs))
            return IsViewDefinitionMember(key) ? needs.Concat(MaterializedNeeds(call)) : needs;
        if (key == Lite + "MigrationBuilder.AddColumn") return ColumnTypeNeeds(call);
        // ORML-379: the three foreign key members are three names, each a full key (a published AddForeignKey that
        // stays the only member of its name, and the two members that were added after it).
        if (key == Lite + "MigrationBuilder.AddForeignKey" || key == Lite + "MigrationBuilder.AddForeignKeyWithActions"
            || key == Lite + "MigrationBuilder.AddCompositeForeignKey"
            || key == Lite + "MigrationBuilder.AddUniqueConstraint"
            || key == Lite + "MigrationBuilder.AddCheckConstraint") return ConstraintAddNeeds(call);
        if (key == Lite + "IndexTerm.JsonKeyOf") return JsonKeyNeeds(call);
        if (key == Lite + "IndexTerm.CustomFieldOf") return CustomFieldNeeds(method);
        if (key == Lite + "IndexMethod.Inverted") return ["InvertedIndex"];
        return IsFilteredIndex(key, definition) ? ["PartialIndex"] : [];
    }

    // CreateIndex and CreateUniqueIndex need PartialIndex only in the overloads that take IndexCondition values
    // (the filter becomes the index's WHERE); the overloads without a filter need nothing, so the name alone
    // cannot decide it. Of has already held the member to the runtime assembly; its last parameter must be an array of
    // that assembly's IndexCondition, and a member without parameters has no last one.
    private static bool IsFilteredIndex(string key, IMethodSymbol method)
    {
        if (key != Lite + "MigrationBuilder.CreateIndex" && key != Lite + "MigrationBuilder.CreateUniqueIndex") return false;
        var runtime = method.ContainingAssembly;
        if (runtime is null || runtime.Name != RuntimeAssembly || method.Parameters.Length == 0) return false;
        var condition = runtime.GetTypeByMetadataName(Lite + "IndexCondition");
        return condition is not null
            && method.Parameters[method.Parameters.Length - 1].Type is IArrayTypeSymbol { ElementType: var element }
            && SymbolEqualityComparer.Default.Equals(element, condition);
    }

    private static bool IsRuntime(IMethodSymbol method) => method.ContainingAssembly?.Name == RuntimeAssembly;

    // A JSON key term is an expression over a document; a constant Number or Boolean order also needs the typed key
    // index. A non-constant order is read here as nothing (the value is not known at build time); MaybeNeeds reports it
    // as ORMLITE063 for a provider that refuses the typed key index.
    private static IEnumerable<string> JsonKeyNeeds(IInvocationOperation? call)
    {
        var order = call?.Arguments.FirstOrDefault(a => a.Parameter?.Name == OrderParameter);
        var typed = order is not null && order.Value.ConstantValue is { HasValue: true, Value: var written }
            && order.Value.Type?.GetMembers().OfType<IFieldSymbol>()
                .Any(f => f.HasConstantValue && Equals(f.ConstantValue, written) && f.Name is "Number" or "Boolean") == true;
        return typed ? ["IndexExpression", "JsonDocument", "TypedJsonKeyIndex"] : ["IndexExpression", "JsonDocument"];
    }

    // A custom field term is an expression over the hidden document column (ORML-312); a DateTimeOffset field (one Nullable
    // level unwrapped) is read as an instant, which PostgreSQL cannot index, so it also needs the typed key index. The type
    // argument is known at the call, unlike an order argument.
    private static IEnumerable<string> CustomFieldNeeds(IMethodSymbol method)
    {
        // A compilation named like the runtime assembly may declare a non-generic CustomFieldOf: not an ORM operation.
        if (method.TypeArguments.Length == 0) return [];
        var type = method.TypeArguments[0];
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            type = nullable.TypeArguments[0];
        return type.ToDisplayString() == "System.DateTimeOffset"
            ? ["IndexExpression", "JsonDocument", "TypedJsonKeyIndex"]
            : ["IndexExpression", "JsonDocument"];
    }

    // A foreign key or a unique constraint needs AlterConstraint; one added with a constant true ifNotExists is decided from the
    // catalogue and also needs CatalogGuard (as AddColumn reads a constant type, an argument that is not a constant adds nothing
    // here; MaybeNeeds reports it as ORMLITE063, and the runtime refuses it).
    private static IEnumerable<string> ConstraintAddNeeds(IInvocationOperation? call)
    {
        var guard = call?.Arguments.FirstOrDefault(a => a.Parameter?.Name == IfNotExistsParameter);
        return guard is not null && guard.Value.ConstantValue is { HasValue: true, Value: true }
            ? ["AlterConstraint", "CatalogGuard"]
            : ["AlterConstraint"];
    }

    // What a call COULD need when the argument its need depends on is not a constant: the value is known only at run time, so
    // ORMLITE016 (which is exact) stays silent and ORMLITE063 (a warning) reports each capability that a listed provider
    // refuses. A call that omits the argument passes the constant default (the compiler writes it into Arguments as an
    // implicit constant), a constant is read by Of, a method group has no arguments, and a member that is not the
    // library's is not looked at: all of those report nothing here.
    internal static IEnumerable<(string Capability, string Argument)> MaybeNeeds(IMethodSymbol method, IInvocationOperation? call)
    {
        if (call is null) return [];
        var definition = method.OriginalDefinition;
        if (!IsRuntime(definition)) return [];
        var key = KeyOf(definition);
        if (key == Lite + "IndexTerm.JsonKeyOf")
            return IsConstantArgument(call, OrderParameter) ? [] : [("TypedJsonKeyIndex", "an order that is not a constant")];
        if (key == Lite + "MigrationBuilder.AddColumn")
            return IsConstantArgument(call, TypeParameter) ? [] : ColumnTypes.Values.Distinct(StringComparer.Ordinal).Select(c => (c, "a column type that is not a constant"));
        // ORML-379: the two members that carry ifNotExists are keyed by their own names (the five-string AddForeignKey
        // has no such argument, so for it IsConstantArgument is true and nothing is reported).
        if (key == Lite + "MigrationBuilder.AddForeignKey" || key == Lite + "MigrationBuilder.AddForeignKeyWithActions"
            || key == Lite + "MigrationBuilder.AddCompositeForeignKey"
            || key == Lite + "MigrationBuilder.AddUniqueConstraint"
            || key == Lite + "MigrationBuilder.AddCheckConstraint")
            return IsConstantArgument(call, IfNotExistsParameter) ? [] : [("CatalogGuard", "an ifNotExists that is not a constant")];
        if (key == Lite + "IndexTerm.CustomFieldOf")
            return method.TypeArguments.Length > 0 && IsUnresolved(method.TypeArguments[0]) ? [("TypedJsonKeyIndex", "a type argument that is a type parameter of the caller")] : [];
        return [];
    }

    // A parameter the member does not have (a lookalike with another shape) is not a non-constant argument.
    private static bool IsConstantArgument(IInvocationOperation call, string parameter)
    {
        var argument = call.Arguments.FirstOrDefault(a => a.Parameter?.Name == parameter);
        return argument is null || argument.Value.ConstantValue.HasValue;
    }

    // The type argument of CustomFieldOf is a type parameter of the caller (or a nullable of one): the field type is
    // decided where the caller is used, so a DateTimeOffset, which PostgreSQL cannot index, cannot be ruled out.
    private static bool IsUnresolved(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            type = nullable.TypeArguments[0];
        // A parameter that is a reference type by its constraints (class, a class type, or a parameter bound to one) cannot
        // be DateTimeOffset, a struct; one constrained to an interface, struct, unmanaged, notnull or nothing can.
        return type is ITypeParameterSymbol parameter && !IsReferenceBound(parameter);
    }

    // Roslyn follows a class-type constraint through a chain of parameters (where T : U, where U : SomeClass answers true
    // for T) but does not follow the 'class' special constraint on a bound parameter (where T : U, where U : class answers
    // false for T), so the chain is walked here; a constraint cycle is a compile error.
    private static bool IsReferenceBound(ITypeParameterSymbol parameter) =>
        parameter.IsReferenceType || parameter.ConstraintTypes.OfType<ITypeParameterSymbol>().Any(IsReferenceBound);

    private static IEnumerable<string> ColumnTypeNeeds(IInvocationOperation? call)
    {
        var argument = call?.Arguments.FirstOrDefault(a => a.Parameter?.Name == TypeParameter);
        if (argument is null || !argument.Value.ConstantValue.HasValue) return [];
        var written = argument.Value.ConstantValue.Value;
        var member = argument.Value.Type?.GetMembers().OfType<IFieldSymbol>()
            .FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, written));
        return member is not null && ColumnTypes.TryGetValue(member.Name, out var need) ? [need] : [];
    }

    // The members that take view definitions (DropViews is read on its own: it needs nothing else).
    private static bool IsViewDefinitionMember(string key) =>
        key == Lite + "MigrationBuilder.CreateView" || key == Lite + "MigrationBuilder.ReplaceView"
        || key == Lite + "MigrationBuilder.CreateViews";

    // A materialized view needs MaterializedView. A ViewDefinition is a run-time value, so the build can read it only
    // where it is written at the call: an object creation of the library's ViewDefinition whose initializer assigns
    // Materialized a constant true, or Query<T>.AsView<TView> of a type declared [View(Materialized = true)]. The
    // params array of CreateViews and DropViews is read element by element. A definition held in a variable, a field
    // or the result of a method, a with-expression, a non-constant Materialized and a collection-expression argument
    // are not read (the run-time refusal remains); a method group has no arguments and adds nothing.
    private static IEnumerable<string> MaterializedNeeds(IInvocationOperation? call) =>
        call is not null && call.Arguments.Any(a => IsMaterialized(a.Value)) ? ["MaterializedView"] : [];

    private static bool IsMaterialized(IOperation? operation)
    {
        while (operation is IConversionOperation conversion) operation = conversion.Operand;
        return operation switch
        {
            IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues.Any(IsMaterialized),
            IObjectCreationOperation creation => IsMaterializedLiteral(creation),
            IInvocationOperation invocation => IsMaterializedAsView(invocation.TargetMethod),
            _ => false,
        };
    }

    private static bool IsMaterializedLiteral(IObjectCreationOperation creation) =>
        IsRuntimeType(creation.Type, "ViewDefinition", 0)
        && creation.Initializer is { } initializer
        && initializer.Initializers.OfType<ISimpleAssignmentOperation>().Any(assignment =>
            assignment.Target is IPropertyReferenceOperation { Property.Name: "Materialized" }
            && assignment.Value.ConstantValue is { HasValue: true, Value: true });

    private static bool IsMaterializedAsView(IMethodSymbol target) =>
        target.Name == "AsView" && IsRuntimeType(target.ContainingType, "Query", 1)
        && target.TypeArguments is [INamedTypeSymbol view]
        && view.GetAttributes().Any(attribute => IsRuntimeType(attribute.AttributeClass, "ViewAttribute", 0)
            && attribute.NamedArguments.Any(named => named.Key == "Materialized" && named.Value.Value is true));

    // A type of the library: a consumer type that reuses the name, or a type of another assembly, is not it.
    private static bool IsRuntimeType(ITypeSymbol? type, string name, int arity) =>
        type is INamedTypeSymbol named && named.Name == name && named.Arity == arity && named.ContainingType is null
        && named.ContainingAssembly?.Name == RuntimeAssembly
        && named.ContainingNamespace?.ToDisplayString() == "Neemle.OrmLite";
}
