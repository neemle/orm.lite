using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.OrmLite.Tests.Unit.Visitors;

// ORML-389 (Architecture Decision 465ce777, version 2): the SOURCE side of the compatibility. A class that implements
// INodeVisitor with exactly the members of release 0.1.0 (the 102 names of the floor, written out as source by the
// test, no hand-written fixture) compiles with no diagnostic against the current interface, because every later
// member has a default body. Compiled with the reference set the generator tests share. Two controls keep the
// instrument honest: leaving ONE old member out is exactly one CS0535 that names it, and leaving ONE of the 21 out is
// still clean.
public sealed class VisitorSourceCompatibilityTests
{
    private static string Source(IEnumerable<string> members)
    {
        var text = new StringBuilder("namespace Fixture;\n\n");
        text.Append("public sealed class OldVisitor : Neemle.OrmLite.Nodes.INodeVisitor\n{\n");
        foreach (var member in members)
            text.Append("    public void Visit(Neemle.OrmLite.Nodes.").Append(member).Append(" node) { }\n");
        return text.Append("}\n").ToString();
    }

    private static List<Diagnostic> Diagnostics(string source)
    {
        var compilation = CSharpCompilation.Create(
            "VisitorSourceFixture",
            [CSharpSyntaxTree.ParseText(source)],
            GeneratorReferences.All,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        return compilation.GetDiagnostics()
            .Where(d => d.Severity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error)
            .ToList();
    }

    private static string Describe(IEnumerable<Diagnostic> diagnostics) =>
        string.Join("\n", diagnostics.Select(d => d.ToString()));

    [Fact(DisplayName = "ORML-389 a class with the 102 members of 0.1.0 compiles, warning-clean")]
    public void The_members_of_0_1_0_compile()
    {
        var diagnostics = Diagnostics(Source(VisitorCompatibilityFloor.NodeVisitorMembers));

        Assert.True(diagnostics.Count == 0, Describe(diagnostics));
    }

    [Fact(DisplayName = "ORML-389 control: leaving one old member out is exactly one CS0535 that names it")]
    public void Leaving_an_old_member_out_does_not_compile()
    {
        var members = VisitorCompatibilityFloor.NodeVisitorMembers.Where(name => name != "Star");

        var diagnostic = Assert.Single(Diagnostics(Source(members)));

        Assert.Equal("CS0535", diagnostic.Id);
        Assert.Contains("INodeVisitor.Visit(Star)", diagnostic.GetMessage());
    }

    [Fact(DisplayName = "ORML-389 control: the old members and 20 of the 21 new ones compile, the 21st is a default")]
    public void Implementing_most_of_the_new_members_compiles()
    {
        var added = RefusalTable.Rows.Keys.Where(name => name != "RenameTable");

        var diagnostics = Diagnostics(Source(VisitorCompatibilityFloor.NodeVisitorMembers.Concat(added)));

        Assert.True(diagnostics.Count == 0, Describe(diagnostics));
    }
}
