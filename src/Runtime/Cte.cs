#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// A named read made from a query (Query.AsCte): the query's rows, its filters and its bound values as they stood
// when it was named. A later change to the query does not reach it. Read it with db.Query(cte), or filter by it with
// WhereIn(column, cte); either renders it as WITH name AS (...) in front of the reading statement.
public sealed class Cte<T>
{
    internal Cte(string name, Select body, IReadOnlyList<object?> parameters, int parameterBase,
        Func<DbDataReader, T> map, ISqlProvider provider, TableFootprint footprint)
    {
        Name = name;
        Body = body;
        Parameters = parameters;
        ParameterBase = parameterBase;
        Map = map;
        Provider = provider;
        Footprint = footprint;
    }

    public string Name { get; }

    internal Select Body { get; }

    internal IReadOnlyList<object?> Parameters { get; }

    // The slot the defining query numbered its first parameter from (non-zero for a WhereIn subquery).
    internal int ParameterBase { get; }

    internal Func<DbDataReader, T> Map { get; }

    internal ISqlProvider Provider { get; }

    // The tables the definition reads and the names it defines, as they stood when it was named.
    internal TableFootprint Footprint { get; }

    internal QueryScope Scope { get; init; }
}
