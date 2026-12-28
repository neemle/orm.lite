// Provenance: ORML-393, section 803 FULL pass, round 1. Reviewer-authored, placed unchanged except this header.
using System;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class MemberLayoutGuardTests
{
    [Fact]
    public void Insufficient_stack_preserves_the_original_member()
    {
        var guard = typeof(OrmGenerator).Assembly.GetType(
            "Neemle.OrmLite.Generator.GeneratorGuard",
            throwOnError: true)!;

        var method = guard.GetMethod(
            "LaidOutOrAsWritten",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        var member = SyntaxFactory.ParseMemberDeclaration(
            "void M() {\n        return;\n}")!;

        var calls = 0;

        MemberDeclarationSyntax Fail(MemberDeclarationSyntax input)
        {
            calls++;
            Assert.Same(member, input);
            throw new InsufficientExecutionStackException();
        }

        Func<MemberDeclarationSyntax, MemberDeclarationSyntax> layout = Fail;

        var result = method.Invoke(null, new object[] { member, layout });

        Assert.Equal(1, calls);
        Assert.Same(member, result);
    }
}
