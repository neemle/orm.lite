// Provenance (ORML-287, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed in tests/unit-allowlist.txt: INodeVisitor gained three abstract members, so a compiled visitor of the previous release no longer loads (introduced, accepted source break); ORML-389 owes the fix or the decision.
using System.Reflection;
using System.Reflection.Emit;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class SecondOpinionVisitorCompatibilityTests
{
    private const string Held = "HELD (section 803.8): ORML-389 owes the fix or the decision (ORML-287 FULL round 1).";

    private static readonly HashSet<Type> AddedNodes =
    [
        typeof(RenameTable),
        typeof(CreateSequence),
        typeof(DropSequence),
    ];

    private static bool IsAdded(MethodInfo method)
    {
        var parameters = method.GetParameters();
        return method.Name == "Visit"
            && parameters.Length == 1
            && AddedNodes.Contains(parameters[0].ParameterType);
    }

    // L8: MAJOR, INTRODUCED.
    // src/Runtime/Nodes/INodeVisitor.Ddl.cs:36
    // Smallest fix: default interface implementations for the three new visits,
    // refusing unsupported operations explicitly.
    //
    // This is a deterministic public-surface size assertion: adding operations
    // must not add mandatory implementation slots to existing visitors.
    [Fact(Skip = Held)]
    public void New_operations_do_not_grow_the_required_visitor_surface()
    {
        Assert.DoesNotContain(
            typeof(INodeVisitor).GetMethods(), method => IsAdded(method) && method.IsAbstract);
    }

    // Emit the same implementation method set that an unchanged parent visitor
    // supplies. The parent diff adds precisely the three excluded overloads.
    // CLR type loading checks these missing slots just as it checks an existing
    // visitor binary after the interface assembly is replaced.
    //
    // No disk artifact, compiler process, or parent assembly file is needed.
    [Fact(Skip = Held)]
    public void A_visitor_with_the_parent_method_set_still_loads_and_visits_old_nodes()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("ParentVisitor_" + Guid.NewGuid().ToString("N")),
            AssemblyBuilderAccess.RunAndCollect);
        var module = assembly.DefineDynamicModule("Visitors");
        var type = module.DefineType(
            "ParentVisitor", TypeAttributes.Public | TypeAttributes.Sealed);
        type.AddInterfaceImplementation(typeof(INodeVisitor));
        type.DefineDefaultConstructor(MethodAttributes.Public);

        foreach (var contract in typeof(INodeVisitor).GetMethods().Where(m => !IsAdded(m)))
        {
            var implementation = type.DefineMethod(
                contract.Name,
                MethodAttributes.Public | MethodAttributes.Virtual
                    | MethodAttributes.Final | MethodAttributes.NewSlot
                    | MethodAttributes.HideBySig,
                contract.ReturnType,
                contract.GetParameters().Select(p => p.ParameterType).ToArray());
            implementation.GetILGenerator().Emit(OpCodes.Ret);
            type.DefineMethodOverride(implementation, contract);
        }

        INodeVisitor? visitor = null;
        var loadFailure = Record.Exception(() =>
        {
            var concrete = type.CreateType()!;
            visitor = (INodeVisitor)Activator.CreateInstance(concrete)!;
        });

        // HEAD fails here with TypeLoadException for a missing new Visit method.
        Assert.Null(loadFailure);
        Assert.NotNull(visitor);
        visitor!.Visit(new Star());
    }
}
