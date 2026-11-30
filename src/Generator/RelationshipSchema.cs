using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator;

/// <summary>One relationship decision governs the baseline schema and its dependent migration sources.</summary>
internal readonly record struct RelationshipSchema(
    ImmutableArray<Entity> Entities, HashSet<(string Entity, string Nav)> Blocked, bool IsEligible)
{
    internal static RelationshipSchema Resolve(
        ImmutableArray<Entity> entities, ProviderSet providers, Action<Diagnostic> report)
    {
        var pairs = new OneToOneAnalysis(report, entities, providers);
        var paired = pairs.Resolve();
        var blocked = NavigationAudit.Report(report, paired);
        var foreignKeys = new ForeignKeyAnalysis(report, paired, blocked, providers);
        var resolved = foreignKeys.Resolve();
        return new RelationshipSchema(resolved, blocked, foreignKeys.Valid && pairs.Valid);
    }
}
