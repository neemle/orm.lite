// Provenance (ORML-287, FULL, round 1): reviewer-authored, placed unchanged except this header, the removal of
// the Skip (the test was HELD, section 803.8, and allow-listed in tests/unit-allowlist.txt) and AddedNodes,
// which grew from the three nodes ORML-287 added to the 21 that INodeVisitor gained after release 0.1.0 (owner
// decision V, ORML-389 comment 3a98c409-f8fb-4916-a279-245f224b0f7e: every one of them has a default body that
// refuses by name). The assertions are unedited; the comments below that speak of three overloads describe the
// reviewer's original case, the set is now 21.
using System.Reflection;
using System.Reflection.Emit;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class SecondOpinionVisitorCompatibilityTests
{
    private static readonly HashSet<Type> AddedNodes =
    [
        typeof(NewUuid),
        typeof(DecimalLit),
        typeof(CustomFieldRead),
        typeof(CustomFieldOperand),
        typeof(With),
        typeof(CommonTable),
        typeof(UnionAll),
        typeof(UniqueDef),
        typeof(CheckDef),
        typeof(DropTrigger),
        typeof(DropFunction),
        typeof(AddConstraint),
        typeof(DropConstraint),
        typeof(InsertSelect),
        typeof(UpdateData),
        typeof(DeleteDataWhere),
        typeof(SetComment),
        typeof(RenameTable),
        typeof(CreateSequence),
        typeof(DropSequence),
        typeof(AlterColumn),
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
    [Fact]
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
    [Fact]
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
