#nullable enable
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

    // What every write of a query shares once its tree is built: the read-only view refusal, the clause guard that
    // refuses a paged or locked query, the RETURNING capability refusal and the soft-delete form of a DELETE.
    internal sealed class WriteCompiler
    {
        private readonly RenderState _state;
        private readonly SelectClauses _select;
        private readonly SoftDeleteMeta? _softDelete;

        private readonly Type _entity;

        internal WriteCompiler(RenderState state, SelectClauses select, SoftDeleteMeta? softDelete, bool isView, Type entity)
        {
            _state = state;
            _select = select;
            _softDelete = softDelete;
            IsView = isView;
            _entity = entity;
        }

        private bool IsView { get; }

        internal Statement Write(Node tree, QueryScope scope = QueryScope.None)
        {
            if (IsView) throw EntityStatements.ReadOnlyView(_state.Table);
            if (VersionedWrite.Versioned(_softDelete))
            {
                if (tree is Delete delete)
                    return VersionedWrite.Purge(_state.Provider, _state.Table, KeysOf(), delete, VersionedWrite.NextOrdinal(delete), scope & ~QueryScope.IncludeVersions);
                VersionedGuard.Refuse(tree, VersionedGuard.Upsert);
            }
            return StatementCompiler.Compile(tree, _state.Provider, StatementKind.Write, _state.Table, scope, true);
        }

        internal Statement Restore(Node tree)
        {
            if (IsView) throw EntityStatements.ReadOnlyView(_state.Table);
            return VersionedWrite.Versioned(_softDelete) && tree is Update update
                ? Versioned("RestoreAsync", update, QueryScope.IncludeDeleted, VersionedWrite.NextOrdinal(update))
                : StatementCompiler.Compile(tree, _state.Provider, StatementKind.Write, _state.Table, QueryScope.IncludeDeleted, true);
        }

        internal Statement QueryWrite(string operation, Node tree, QueryScope scope)
        {
            if (IsView) throw EntityStatements.ReadOnlyView(_state.Table);
            ClauseGuard.Require(_select, operation, ClauseRule.Write);
            if (VersionedWrite.Versioned(_softDelete))
            {
                if (tree is Update update) return Versioned(operation, update, scope, _state.ParamBase + _state.Params.Count);
                if (tree is Delete delete) return VersionedWrite.Purge(_state.Provider, _state.Table, KeysOf(), delete,
                    _state.ParamBase + _state.Params.Count, scope);
            }
            return StatementCompiler.Compile(tree, _state.Provider, StatementKind.Write, _state.Table, scope, true);
        }

        private List<string> KeysOf()
        {
            var descriptor = OrmMeta.ReadDescriptor(_entity);
            return descriptor is { KeyColumns.Count: > 0 }
                ? descriptor.KeyColumns.Select(k => k.Column).ToList()
                : [_softDelete!.KeyColumn ?? throw new InvalidOperationException(_state.Table + " names no key column.")];
        }

        private Statement Versioned(string operation, Update update, QueryScope scope, int nextOrdinal)
        {
            if (update.Returning is not null)
                throw new NotSupportedException(operation + " of a row-versioned entity cannot return columns: it writes a new version in a statement of its own.");
            return VersionedWrite.Plan(_state.Provider, _state.Table, KeysOf(), OrmMeta.Get(_entity).Columns, update,
                nextOrdinal, scope);
        }

        internal void RequireReturning(string affected)
        {
            if (!_state.Allows(Capability.Returning))
                throw _state.Refusal(Capability.Returning, "a write that returns columns",
                    $"{_state.ProviderName} cannot return columns from a write; select the affected {affected} first, "
                    + "inside the same transaction.");
        }

        internal Node DeleteTree(Where? where, Returning? returning = null) =>
            _softDelete is null
                ? new Delete(new TableRef(_state.Table), where, returning)
                : new Update(
                    new TableRef(_state.Table),
                    [new Assignment(new ColumnRef(_state.Col(_softDelete.Column)), new ClockNow())],
                    where,
                    returning);
    }
