#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// The named reads a query reads from. Each one's bound values are appended to the query's own when it is attached,
// so its parameters take slots no other parameter of the statement has (the WhereIn subquery merge does the same).
internal sealed class CommonTableClauses
{
    private readonly List<(object Source, CommonTable Table)> _tables = new();

    internal int Count => _tables.Count;

    internal IEnumerable<CommonTable> Tables => _tables.Select(t => t.Table);

    internal With? With => _tables.Count == 0 ? null : new With(NodeList.Of(Tables));

    internal void Attach<TOther>(Cte<TOther> cte, RenderState state)
    {
        if (cte.Provider.Id != state.Provider.Id)
            throw new InvalidOperationException(
                $"the common table expression {cte.Name} was made for {cte.Provider.Id} and cannot be read by a "
                + $"{state.Provider.Id} query.");
        foreach (var (source, table) in _tables)
        {
            if (table.Table != cte.Name) continue;
            if (ReferenceEquals(source, cte)) return;
            throw new InvalidOperationException(
                $"two different common table expressions are named {cte.Name} in one query; give each its own name.");
        }
        var slot = state.ParamBase + state.Params.Count;
        state.Params.AddRange(cte.Parameters);
        _tables.Add((cte, new CommonTable(cte.Name, cte.Body, slot - cte.ParameterBase)));
    }
}
