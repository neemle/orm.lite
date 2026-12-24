#nullable enable
using System.Linq.Expressions;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

    internal static class ColumnSums
    {
        internal static Node Sum(Expression source, Node column) =>
            PredicateTranslator.IsDecimal(source)
                ? new Aggregate(AggregateFn.DecimalSumOrZero, column, DeclaredScale(source, (ColumnRef)column))
                : new Aggregate(AggregateFn.SumOrZero, column);

        private static int DeclaredScale(Expression source, ColumnRef column)
        {
            while (true)
            {
                if (source is MemberExpression { Expression: { } owner }) source = owner;
                else if (source is UnaryExpression unary) source = unary.Operand;
                else break;
            }
            return OrmMeta.ReadDescriptor(source.Type)?.Columns
                .FirstOrDefault(c => c.Column == column.Column)?.Scale ?? 0;
        }
    }
