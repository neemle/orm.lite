// Provenance (§3.3): ORML-178, FULL, round 1; reviewer-authored, placed unchanged except this header.
using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Navigation;

public sealed class CollectionLostKeyAttackTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Refusing_a_collection_preserves_whether_a_key_was_lost(
        bool isKey)
    {
        var keyAttribute = isKey ? "[Key]" : "";

        var result = Generate.Run($$"""
            [Table("attack_owners")]
            public class Owner
            {
                public Guid Id { get; set; }
                public string Label { get; set; } = "";

                {{keyAttribute}}
                public System.Collections.Generic.List<Vw> Items
                    { get; set; } = new();
            }

            [View("attack_view")]
            public class Vw
            {
                [Key] public Guid Id { get; set; }
                public Guid OwnerId { get; set; }
            }
            """);

        Assert.Contains("'Owner.Items'",
            result.Single("ORMLITE023").GetMessage());
        Assert.DoesNotContain("LoadItemsAsync", result.Text);
        Assert.Empty(result.CompileErrors);

        // Restrict the assertion to OwnerOrm: VwOrm has read-only
        // UpdateAsync/DeleteAsync stubs of its own.
        var owner = CSharpSyntaxTree.ParseText(result.Text)
            .GetRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.ValueText == "OwnerOrm");

        var keyedMethods = owner.Members
            .OfType<MethodDeclarationSyntax>()
            .Select(m => m.Identifier.ValueText)
            .Where(n => n is "GetAsync" or "UpdateAsync" or "DeleteAsync")
            .Distinct()
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        var expected = isKey
            ? Array.Empty<string>()
            : new[] { "DeleteAsync", "GetAsync", "UpdateAsync" };

        Assert.Equal(expected, keyedMethods);
    }
}
