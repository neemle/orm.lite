using System.Reflection;
using System.Reflection.Emit;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.Visitors;

// Emits, at run time, the two classes of ORML-389: a visitor that has exactly the members INodeVisitor had at release
// 0.1.0 (literal A of the floor) and a StandardSerializer subclass that overrides exactly the members that class made
// abstract then (literal B). The loader checks their slots as it checks a binary compiled against that release, so
// nothing is compiled, written to disk or read from the release. Every body throws a SENTINEL
// InvalidOperationException, so a default that reaches an old member (a visit of the children) shows as the wrong
// exception type, never as a silent pass.
internal static class EmittedVisitor
{
    internal const string VisitorName = "V010Visitor";

    internal const string SerializerName = "V010Serializer";

    internal const string Sentinel = "an old member was reached";

    private static int _assemblies;

    internal static INodeVisitor Visitor() =>
        (INodeVisitor)Activator.CreateInstance(
            Emit(VisitorName, typeof(object), VisitorCompatibilityFloor.NodeVisitorMembers))!;

    internal static StandardSerializer Serializer() =>
        (StandardSerializer)Activator.CreateInstance(
            Emit(SerializerName, typeof(StandardSerializer), VisitorCompatibilityFloor.SerializerAbstractMembers))!;

    internal static Type Emit(string name, Type parent, IEnumerable<string> members)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("Emitted_" + Interlocked.Increment(ref _assemblies)), AssemblyBuilderAccess.RunAndCollect);
        var type = assembly.DefineDynamicModule("Emitted").DefineType(
            name, TypeAttributes.Public | TypeAttributes.Sealed, parent);
        var direct = parent == typeof(object);
        if (direct) type.AddInterfaceImplementation(typeof(INodeVisitor));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        foreach (var member in members) DefineVisit(type, member, direct);
        return type.CreateType()!;
    }

    private static void DefineVisit(TypeBuilder type, string member, bool direct)
    {
        var node = typeof(Node).Assembly.GetType("Neemle.OrmLite.Nodes." + member, throwOnError: true)!;
        var attributes = MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig;
        if (direct) attributes |= MethodAttributes.Final | MethodAttributes.NewSlot;
        var method = type.DefineMethod("Visit", attributes, typeof(void), [node]);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldstr, Sentinel);
        il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor([typeof(string)])!);
        il.Emit(OpCodes.Throw);
        if (direct) type.DefineMethodOverride(method, typeof(INodeVisitor).GetMethod("Visit", [node])!);
    }
}
