#nullable enable
using System.Linq.Expressions;

namespace Neemle.OrmLite;

// The column path of a member a query lambda reads: `x.Title` is the property Title, and `x.Address.City`, where
// Address is an [Embedded] property, is the flattened property "Address.City" that the generated descriptor maps to its
// prefixed column. Any other chain (`x.Title.Length`) is not a column.
internal static class EmbeddedPath
{
    internal static ParameterExpression? Root(Expression e) => e is MemberExpression m
        ? m.Expression switch
        {
            ParameterExpression p => p,
            MemberExpression { Expression: ParameterExpression p } c
                when c.Member.IsDefined(typeof(EmbeddedAttribute), false) => p,
            _ => null,
        }
        : null;

    // Called for a member that is a column (Root is not null), so a member owner is the [Embedded] container.
    internal static string Name(MemberExpression m) =>
        m.Expression is MemberExpression c ? c.Member.Name + "." + m.Member.Name : m.Member.Name;
}
