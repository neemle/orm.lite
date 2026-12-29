using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator;

internal sealed class PolicySourceEmitter
{
    private readonly ImmutableArray<Entity> _entities;
    private readonly Dictionary<string, List<(int Index, PolicyLoader Loader)>> _unbraced =
        new(StringComparer.Ordinal);

    internal PolicySourceEmitter(ImmutableArray<Entity> entities, HashSet<(string Entity, string Nav)> blocked)
    {
        _entities = entities.Select(e => PolicyDiagnostics.Issues(e, entities, blocked).Any()
            ? e with { LoadingPolicy = null } : e).ToImmutableArray();
    }

    internal IEnumerable<CsMember> Members(Entity emitted, CsTypeDeclaration built)
    {
        var members = new List<CsMember>();
        var entity = _entities.Single(e => e.Type == emitted.Type);
        if (!GraphEmitter.Supported(entity)) return members;
        var existing = new HashSet<string>(built.Members.OfType<CsMethod>().Select(m => m.Name));
        members.AddRange(PolicyKeyedEmitter.Members(entity));
        var unbraced = new List<(int Index, PolicyLoader Loader)>();
        foreach (var loader in PolicyLoaderEmitter.Members(entity, existing, _entities))
            if (loader.Built is { } method) members.Add(method);
            else unbraced.Add((built.Members.Count + members.Count, loader));
        if (PolicyRegistrationEmitter.Member(entity) is { } registration) members.Add(registration);
        if (unbraced.Count > 0) _unbraced.Add(entity.Type + "Orm", unbraced);
        return members;
    }

    internal IEnumerable<string> Inserted(Entity entity) => _unbraced.TryGetValue(entity.Type + "Orm", out var loaders)
        ? loaders.SelectMany(l => l.Loader.Names) : [];

    internal void Initialize(InitPlan plan)
    {
        var calls = _entities
            .Where(e => GraphEmitter.Supported(e) && PolicyRegistrationEmitter.Registers(e))
            .Select(e => Cs.Statement(Cs.Id(e.Type + "Orm").Dot("RegisterPolicies").Of())).ToArray();
        if (calls.Length > 0) plan.Phase("RegisterPolicies", calls);
    }

    internal string Insert(string type, string source)
    {
        if (!_unbraced.ContainsKey(type)) return source;
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var space = root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().Single();
        var text = new StringBuilder(source.Length);
        var copied = 0;
        foreach (var insertion in space.Members.OfType<ClassDeclarationSyntax>().SelectMany(Insertions)
            .OrderBy(i => i.Offset).ThenBy(i => i.Order))
        {
            text.Append(source, copied, insertion.Offset - copied).Append(insertion.Text);
            copied = insertion.Offset;
        }
        return text.Append(source, copied, source.Length - copied).ToString();
    }

    private IEnumerable<(int Offset, int Order, string Text)> Insertions(ClassDeclarationSyntax type)
    {
        if (!_unbraced.TryGetValue(type.Identifier.ValueText, out var loaders)) yield break;
        for (var i = 0; i < loaders.Count; i++)
        {
            var next = loaders[i].Index;
            var offset = next < type.Members.Count
                ? type.Members[next].FullSpan.Start
                : type.CloseBraceToken.FullSpan.Start;
            yield return (offset, i, "\n    " + loaders[i].Loader.Unbraced + "\n");
        }
    }
}
