#nullable enable
using System;

namespace Neemle.OrmLite;

public static class CteQueries
{
    // db.Query(cte): a query over the rows of a named read. It filters, orders, pages and projects like any query
    // and runs as one statement, WITH name AS (...) SELECT ... FROM name. It reads only; a write refuses.
    [RequiresCapability(Capability.CommonTableExpression)]
    public static Query<T> Query<T>(this OrmContext db, Cte<T> cte)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(cte);
        return Neemle.OrmLite.Query<T>.Over(db, cte, attach: true);
    }
}
