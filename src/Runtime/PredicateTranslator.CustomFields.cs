#nullable enable
using System;
using System.Linq.Expressions;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// The custom-field markers of Db (ORML-311): Db.CustomField<T> as a comparison operand and an order key, Db.CustomFieldHas
// and Db.CustomFieldContains as predicates. The read is one CustomFieldRead node with the field name as a quoted literal
// (the name is checked against its grammar first), the value one bound canonical text.
internal sealed partial class PredicateTranslator
{
    // True only while the Where predicate of Query<T> is being translated: a marker anywhere else is refused by name.
    private bool _markersAllowed;

    internal Node WherePredicate(ParameterExpression root, Expression body)
    {
        var allowed = _markersAllowed;
        _markersAllowed = true;
        try
        {
            return Predicate(root, body);
        }
        finally
        {
            _markersAllowed = allowed;
        }
    }

    private Node? CallDbCustomField(MethodCallExpression mc)
    {
        switch (mc.Method.Name)
        {
            case CustomFieldMarkers.Read: return TranslateCustomFieldFlag(mc);
            case CustomFieldMarkers.Has: return TranslateCustomFieldHas(mc);
            case CustomFieldMarkers.Contains: return TranslateCustomFieldContains(mc);
            default: return null;
        }
    }

    // Db.CustomField<bool> standing alone as a predicate, as a bool column does.
    private Node TranslateCustomFieldFlag(MethodCallExpression mc)
    {
        var (read, kind, _) = CustomFieldReadOf(mc, requireComparable: true);
        if (kind != CustomFieldKind.Boolean)
            throw CustomFieldMarkers.Refuse(
                mc.Method.Name, "as a predicate by itself unless T is bool: compare it with a value, or use Db.CustomFieldHas");
        return new Compare(CompareOp.Equal, read, new CustomFieldOperand(_state.Bind("true"), CustomFieldKind.Boolean));
    }

    private Node TranslateCustomFieldHas(MethodCallExpression mc) =>
        new IsNotNull(CustomFieldReadOf(mc, requireComparable: false).Read);

    // Total: false for an absent field, a JSON null and a value that is not a list, so a NOT over it is the opposite
    // rows and not NULL.
    private Node TranslateCustomFieldContains(MethodCallExpression mc)
    {
        var (_, document, name) = CustomFieldTarget(mc);
        var value = Eval(mc.Arguments[2]) as string
            ?? throw new ArgumentNullException(
                "value",
                "Db.CustomFieldContains tests for an exact string in a list, and a null value binds SQL NULL, which "
                + "matches nothing. Test the field with Db.CustomFieldHas, or pass a string.");
        return new Coalesce(
            new JsonArrayContainsString(document, new StringLit(name), _state.Bind(value)), new BoolLit(false));
    }

    private Node CustomFieldComparison(Expression left, Expression right, CompareOp op)
    {
        var markerLeft = CustomFieldMarkers.IsCustomField(left);
        var markerRight = CustomFieldMarkers.IsCustomField(right);
        if (markerLeft && markerRight)
            throw CustomFieldMarkers.Refuse(CustomFieldMarkers.Read, "against another custom field: one side must be a value");
        var call = CustomFieldMarkers.Of(markerLeft ? left : right)!;
        return CustomFieldCompared(call, markerLeft ? right : left, markerLeft ? op : Mirror(op));
    }

    // C# has no < on a string, a Guid or a bool, so a range over them is written with the three-way compare against zero:
    // string.CompareOrdinal(Db.CustomField<string>(..), value) < 0, or Db.CustomField<Guid>(..).CompareTo(value) >= 0, the
    // call on either side and the zero on either side. It is the same comparison as `marker op value`.
    private Node? CustomFieldAgainstZero(Expression left, Expression right, CompareOp op)
    {
        var (call, zeroLeft) = Unwrap(right) is ConstantExpression { Value: 0 } ? (Unwrap(left), false)
            : Unwrap(left) is ConstantExpression { Value: 0 } ? (Unwrap(right), true) : (null, false);
        if (call is not MethodCallExpression { Method.Name: "CompareTo" or "CompareOrdinal" } compare) return null;
        if (compare.Arguments.Count != (compare.Object is null ? 2 : 1)) return null;
        var (a, b) = compare.Object is { } self ? (self, compare.Arguments[0]) : (compare.Arguments[0], compare.Arguments[1]);
        if (!CustomFieldMarkers.IsCustomField(a) && !CustomFieldMarkers.IsCustomField(b)) return null;
        if (CustomFieldMarkers.IsCustomField(a) && CustomFieldMarkers.IsCustomField(b))
            throw CustomFieldMarkers.Refuse(CustomFieldMarkers.Read, "against another custom field: one side must be a value");
        var aboutMarker = zeroLeft ? Mirror(op) : op;
        var markerFirst = CustomFieldMarkers.IsCustomField(a);
        return CustomFieldCompared(
            CustomFieldMarkers.Of(markerFirst ? a : b)!, markerFirst ? b : a, markerFirst ? aboutMarker : Mirror(aboutMarker));
    }

    // The comparison `marker op value`.
    private Node CustomFieldCompared(MethodCallExpression call, Expression other, CompareOp op)
    {
        if (IsColumn(other))
            throw CustomFieldMarkers.Refuse(CustomFieldMarkers.Read, "against a column: one side must be a value");
        var (read, kind, type) = CustomFieldReadOf(call, requireComparable: true);
        var value = Eval(other);
        if (value is null && op is CompareOp.Equal) return new IsNull(read);
        if (value is null && op is CompareOp.NotEqual) return new IsNotNull(read);
        if (value is null)
            throw new NotSupportedException(
                "Db.CustomField cannot be compared with a null value using a relational operator (<, <=, > or >=): the "
                + "comparison is never true, so it would select no row at all. Nothing was executed. Test the field with "
                + "== null or != null, or work the value out first and pass one that is not null.");
        var text = _state.Bind(CustomFieldKinds.Canonical(value, type, "Db.CustomField<" + TypeName(type) + ">"));
        Node operand = kind == CustomFieldKind.Text ? text : new CustomFieldOperand(text, kind);
        return new Compare(op, read, operand);
    }

    // An order key: the one place besides the Where predicate where a marker is valid.
    private Node CustomFieldOrderTerm(Expression e)
    {
        var allowed = _markersAllowed;
        _markersAllowed = true;
        try
        {
            return CustomFieldReadOf(CustomFieldMarkers.Of(e)!, requireComparable: true).Read;
        }
        finally
        {
            _markersAllowed = allowed;
        }
    }

    // The read of a marker call: the field name checked first (ArgumentException before any statement), the document
    // a CustomFields column of the entity queried, T one of the comparable types.
    private (CustomFieldRead Read, CustomFieldKind Kind, Type Type) CustomFieldReadOf(
        MethodCallExpression call, bool requireComparable)
    {
        var (marker, document, name) = CustomFieldTarget(call);
        var type = call.Method.IsGenericMethod ? call.Method.GetGenericArguments()[0] : typeof(bool);
        if (!requireComparable) return (new CustomFieldRead(document, name, CustomFieldKind.Present), CustomFieldKind.Present, type);
        var kind = CustomFieldKinds.Of(type) ?? throw new NotSupportedException(
            $"Db.{marker}<{TypeName(type)}> reads a type a custom field cannot be compared or ordered as. The comparable "
            + $"types are {string.Join(", ", CustomFieldKinds.ComparableNames)}, and the nullable form of each. "
            + "Nothing was executed. To test a list use Db.CustomFieldContains, to test presence Db.CustomFieldHas.");
        return (new CustomFieldRead(document, name, kind), kind, type);
    }

    private (string Marker, Node Document, string Name) CustomFieldTarget(MethodCallExpression call)
    {
        var marker = call.Method.Name;
        var name = CustomFieldNames.Require(Eval(call.Arguments[1]) as string);
        if (!_markersAllowed)
            throw CustomFieldMarkers.Refuse(marker, "here: a join, an Exists, a projection, a SET value or any other clause");
        _state.RequireJsonDocument("read a custom field in a query");
        if (!IsColumn(call.Arguments[0]) || Unwrap(call.Arguments[0]).Type != typeof(CustomFields))
            throw CustomFieldMarkers.Refuse(marker, "on anything but a CustomFields property of the entity being queried");
        return (marker, PlainColumnOf(call.Arguments[0]), name);
    }

    private static string TypeName(Type type) =>
        Nullable.GetUnderlyingType(type) is { } inner ? inner.Name + "?" : type.Name;
}
