#nullable enable
using System;
using System.Linq.Expressions;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

    // The EXISTS term of Query<T>.WhereExists: the outer row stays the query's own table, the inner row gets a fresh
    // alias, and the predicate is translated with both in scope.
    internal static class CorrelatedExists
    {
        internal static Node Of(
            RenderState state, PredicateTranslator translator, Type other, LambdaExpression predicate)
        {
            var outer = predicate.Parameters[0];
            var inner = predicate.Parameters[1];
            var meta = OrmMeta.Get(other);
            var mark = state.AliasMark;
            var alias = state.NextAlias();
            state.Scope[outer] = (new TableRef(state.Table), state.Col);
            state.Scope[inner] = (new AliasRef(alias), meta.Col);
            // The inner read is recorded inside the scope, so a refused read gives back what the predicate read too.
            return new Exists(state.Scoped(predicate.Parameters, mark, () =>
                translator.CorrelatedSelect(other, meta.Table, alias, [new IntLit(1)], translator.Translate(predicate.Body))));
        }
    }
