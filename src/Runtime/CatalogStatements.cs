#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal static class CatalogStatements
{
    private static readonly Regex Identifier = new(@"\A[a-z][a-z0-9_]*\z", RegexOptions.CultureInvariant);

    internal static string Name(string identifier) =>
        Identifier.IsMatch(identifier) ? identifier : throw new ArgumentException("not an identifier: " + identifier);

    internal static Statement Compile(ISqlProvider provider, Node tree, StatementKind kind = StatementKind.Read) =>
        StatementCompiler.Compile(tree, provider, kind);

    internal static void Bind(DbCommand cmd, Statement statement)
    {
        foreach (var parameter in statement.Parameters) cmd.AddParam(parameter.Name, parameter.Value);
    }

    private static Compare Eq(Node left, Node right) => new(CompareOp.Equal, left, right);

    private static Param P(int ordinal, string alias, object? value) => new(ordinal, value, alias);

    private static ColumnRef Column(string name) => new(Name(name));

    internal static Node ExistingTables(IReadOnlyList<string> tables) =>
        new ExistingTablesQuery(P(0, "tables", tables.ToArray()));

    internal static Node ConstraintColumns(ConstraintSource source, string name) =>
        new ConstraintColumnsOf(source, P(0, "n", name));

    internal static Node? TrashUnion(
        IReadOnlyList<ISoftEntry> entries, SoftTrashFilter filter, Guid tenant, int limit, int offset)
    {
        var branches = new List<Node>();
        foreach (var entry in entries)
            if (TrashBranch(entry, filter, tenant) is { } branch) branches.Add(branch);
        if (branches.Count == 0) return null;
        return new SoftTrashUnion(NodeList.Of(branches), P(2, "lim", limit), P(3, "off", offset));
    }

    private static bool TrashListed(ISoftEntry entry, SoftTrashFilter filter)
    {
        if (entry.KeyColumn.Length == 0) return false;
        if (filter.EntityToken is { } wanted && !string.Equals(entry.EntityToken, wanted, StringComparison.Ordinal))
            return false;
        if (entry.Platform) return filter.IncludePlatform;
        if (entry.TenantColumn is not { } tenantColumn) return false;
        return filter.IncludePlatform || !string.Equals(tenantColumn, entry.KeyColumn, StringComparison.Ordinal);
    }

    private static Node? TrashBranch(ISoftEntry entry, SoftTrashFilter filter, Guid tenant)
    {
        if (!TrashListed(entry, filter)) return null;

        Node? tenantPredicate = entry.Platform ? null : Eq(Column(entry.TenantColumn!), P(0, "w", tenant));
        var projectColumn = SoftTrashRead.ProjectColumnOf(entry);
        if (filter.ProjectId is not null && projectColumn is null) return null;

        var terms = new List<Node>();
        if (tenantPredicate is not null) terms.Add(tenantPredicate);
        terms.Add(new IsNotNull(Column(entry.SoftColumn)));
        if (filter.ProjectId is { } project) terms.Add(Eq(Column(projectColumn!), P(1, "p", project)));

        Name(entry.EntityToken);
        return new SoftTrashBranch(
            entry.EntityToken, Name(entry.Table), Name(entry.KeyColumn),
            entry.LabelColumn is { } label ? Name(label) : null,
            Name(entry.SoftColumn), projectColumn is { } c ? Name(c) : null,
            new Where(NodeList.Of(terms)));
    }
}
