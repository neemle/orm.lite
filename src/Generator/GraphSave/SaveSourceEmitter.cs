using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator.GraphSave;

internal sealed class SaveSourceEmitter(ImmutableArray<Entity> entities, PolicySourceEmitter policy)
{
    private readonly Dictionary<string, List<string>> _tokens = new(StringComparer.Ordinal);

    internal IEnumerable<CsMember> Members(Entity entity, CsTypeDeclaration built)
    {
        if (!SaveBindingEmitter.Supported(entity)) return [];
        var relations = SaveNavigationEmitter.All(entity, entities).ToArray();
        var reserved = BuiltNames.Of([built]).Concat(policy.Inserted(entity)).ToArray();
        _tokens.Add(entity.Type + "Orm", SaveTokenEmitter.Members(entity, relations, reserved).ToList());
        return [SaveBindingEmitter.Registration(entity, relations)];
    }

    internal void Initialize(InitPlan plan)
    {
        var groups = entities.Where(SaveBindingEmitter.Supported).Chunk(20).ToArray();
        for (var i = 0; i < groups.Length; i++)
            plan.Phase("RegisterSave" + i, groups[i]
                .Select(e => Cs.Statement(Cs.Id(e.Type + "Orm").Dot("RegisterSave").Of())));
    }

    internal string Augment(string source)
    {
        if (_tokens.Count == 0) return source;
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var types = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => _tokens.ContainsKey(c.Identifier.ValueText)).ToArray();
        return SyntaxSplice.ReplaceNodes(root, types,
            type => type.AddMembers(_tokens[type.Identifier.ValueText].Select(Parse).ToArray())).ToFullString();
    }

    private static MemberDeclarationSyntax Parse(string source) => SyntaxFactory.ParseMemberDeclaration(source)!
        .NormalizeWhitespace().WithLeadingTrivia(SyntaxFactory.LineFeed).WithTrailingTrivia(SyntaxFactory.LineFeed);
}
