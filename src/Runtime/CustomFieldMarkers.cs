#nullable enable
using System;
using System.Linq.Expressions;

namespace Neemle.OrmLite;

// The one place that knows what a custom-field marker call looks like and the one refusal every translator that meets
// one uses (ORML-311). A marker is valid in the Where predicate and the order terms of Query<T> only; wherever else a
// translator reaches one (a join, an Exists, a projection, an aggregate, a grouping, a SET value, a view) it is refused
// by name here, before anything is rendered or executed.
internal static class CustomFieldMarkers
{
    internal const string Read = "CustomField";

    internal const string Has = "CustomFieldHas";

    internal const string Contains = "CustomFieldContains";

    internal static MethodCallExpression? Of(Expression e)
    {
        while (e is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } u) e = u.Operand;
        return e is MethodCallExpression { Method: { DeclaringType: { } owner } method } call
            && owner == typeof(Db) && method.Name is Read or Has or Contains
            ? call
            : null;
    }

    internal static bool IsCustomField(Expression e) => Of(e) is { Method.Name: Read };

    internal static NotSupportedException Refuse(string marker, string reason) =>
        new($"Db.{marker} cannot be used {reason}. It is a query marker for the Where predicate and the OrderBy, "
            + "OrderByDescending, ThenBy and ThenByDescending keys of Query<T>. Nothing was executed.");

    // A selector the translator turns into a column (a projection, an aggregate, a grouping key, a SET target): a marker
    // is not one.
    internal static void RefuseAsColumn(Expression selector)
    {
        if (Of(selector) is { } call)
            throw Refuse(call.Method.Name, "as a column or a selected value: it reads inside the query's own predicate and order only");
    }
}
