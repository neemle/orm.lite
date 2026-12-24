#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using System.Threading;
using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

    public sealed class Query<T>
    {
        private readonly string _table;
        private readonly Func<DbDataReader, T> _map;
        private readonly Func<string, string> _col;
        private readonly List<Node> _where = new List<Node>();
        private readonly Node? _variant;
        private readonly SoftDeleteMeta? _softDelete;
        private QueryScope _scope;

        private QueryScope? OwnScope => _scope == QueryScope.None ? null : _scope;
        private readonly List<object?> _params = new List<object?>();
        private readonly OrmContext _db;
        private readonly RenderState _state;
        private readonly StatementExecutor _exec;
        private UnitOfWork? _streamUnit;
        private readonly PredicateTranslator _translator;
        private readonly SetClauses _setClauses;
        private readonly SetTerms _set;
        private readonly JsonClauses _json;
        private readonly WriteStatements _writes;
        private readonly WriteCompiler _compiler;
        private readonly RowWrites<T> _rows;
        private readonly SelectClauses _select;
        private readonly RowLockClauses _locks;
        private readonly AggregateClauses _aggregates;
        private readonly List<Node> _projection = new List<Node>();
        private readonly bool _overCte;

        public Query(OrmContext db, Func<DbDataReader, T> map) : this(db, map, null)
        {
        }

        private Query(OrmContext db, Func<DbDataReader, T> map, string? cte)
        {
            var meta = OrmMeta.Get(typeof(T));
            _db = db; _table = cte ?? meta.Table; _map = map; _col = meta.Col;
            OrmMeta.TryGetSoftDelete(typeof(T), out _softDelete);
            _overCte = cte is not null;
            _state = new RenderState(db.Provider, _table, _col, _params);
            // A query over a named read reads no table of that name; Over names it instead.
            if (cte is null) _state.Footprint.Read(_table);
            _exec = new StatementExecutor(db.DataSource, _state) { ReadsOnly = db.ReadsOnly };
            _select = new SelectClauses(_table, _state.Footprint);
            _translator = new PredicateTranslator(_state);
            _setClauses = new SetClauses(_state.Quote, column => RowResolver.RefuseGeneratedKey<T>([column], "column"));
            _set = new SetTerms(_state, _translator, _setClauses, OrmMeta.ReadDescriptor(typeof(T)));
            _json = new JsonClauses(_state, _translator, _setClauses);
            var descriptor = OrmMeta.ReadDescriptor(typeof(T));
            _writes = new WriteStatements(_state, _softDelete, SingleTable.Kind(descriptor));
            _compiler = new WriteCompiler(_state, _select, _softDelete, OrmMeta.IsView(typeof(T)), typeof(T));
            _rows = new RowWrites<T>(_translator, _writes);
            _locks = new RowLockClauses(_state, _select);
            _aggregates = new AggregateClauses(_state, _translator);
            // A variant's own value is a declared constant, written as a literal: a parameter bound here would take
            // slot 0 before a WhereIn sets this query's parameter base. WhereNode adds it to every rendered WHERE.
            _variant = SingleTable.Filter(descriptor);
        }

        // A query over the rows of a named read.
        internal static Query<T> Over(OrmContext db, Cte<T> cte, bool attach)
        {
            var query = new Query<T>(db, cte.Map, cte.Name);
            query._scope = cte.Scope;
            query._state.QueryScope = cte.Scope;
            if (attach) query._select.Tables.Attach(cte, query._state);
            return query;
        }

        // Names this query's rows, filters and bound values as they stand now.
        [RequiresCapability(Capability.CommonTableExpression)]
        public Cte<T> AsCte(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (string.Equals(name, HierarchyStatement.Name, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    $"{name} is the name the tree reads (AncestorsAsync, DescendantsAsync) give their own walk; give "
                    + "the common table expression another name.", nameof(name));
            var bytes = System.Text.Encoding.UTF8.GetByteCount(name);
            if (_db.Provider.Capabilities.MaxIdentifierBytes is { } limit && bytes > limit)
                throw new IdentifierTooLongException(_db.Provider.Id, "common table expression", name, bytes, limit);
            if (_state.Footprint.Mentions(name))
                throw new ArgumentException(
                    $"a common table expression named {name} would hide the table it reads; give it another name.",
                    nameof(name));
            if (_state.Redactions.Count != 0)
                throw new InvalidOperationException(
                    "a query with Redact or RedactWhen cannot be named: a read of the name would not know which "
                    + "columns were hidden. Name the query without the mask and redact the query that reads it.");
            return new Cte<T>(name, BuildSelect(), _params.ToList(), _state.ParamBase, _map, _db.Provider,
                _state.Footprint.Copy())
            {
                Scope = _scope,
            };
        }

        public Query<T> IncludingDeleted() => Scoped(QueryScope.IncludeDeleted);

        public Query<T> IncludingVersions()
        {
            RequireVersioned("IncludingVersions");
            return Scoped(QueryScope.IncludeVersions);
        }

        private Query<T> Scoped(QueryScope flags)
        {
            _scope |= flags;
            _state.QueryScope = _scope;
            return this;
        }

        private void RequireVersioned(string operation)
        {
            if (_softDelete is { Mode: RowHistoryMode.Orm }) return;
            throw new RowHistoryModeException(_table, _softDelete?.Mode ?? RowHistoryMode.Off, RowHistoryRefusal.Disabled, operation);
        }

        private Where? WhereNode()
        {
            var terms = new List<Node>();
            if (_variant is not null) terms.Add(_variant);
            terms.AddRange(_where);
            return terms.Count == 0 ? null : new Where(NodeList.Of(terms));
        }

        public Query<T> On(DbConnection connection, DbTransaction? transaction = null)
        {
            _exec.On(connection, transaction);
            _streamUnit = null;
            return this;
        }

        public Query<T> On(UnitOfWork unitOfWork)
        {
            if (unitOfWork is null) throw new ArgumentNullException(nameof(unitOfWork));
            On(unitOfWork.Connection, unitOfWork.Transaction);
            _streamUnit = unitOfWork;
            return this;
        }

        public Statement CompileUpsert(
            Row<T> row,
            IReadOnlyList<Expression<Func<T, object?>>> conflictColumns,
            OnConflict action,
            IReadOnlyList<UpsertSet<T>>? sets = null,
            IReadOnlyList<Expression<Func<T, object?>>>? returning = null) =>
            CompileWrite(_rows.Upsert(row, conflictColumns, action, sets, returning).Tree);

        public (string Sql, List<object?> Parameters) RenderUpsert(
            Row<T> row,
            IReadOnlyList<Expression<Func<T, object?>>> conflictColumns,
            OnConflict action,
            IReadOnlyList<UpsertSet<T>>? sets = null,
            IReadOnlyList<Expression<Func<T, object?>>>? returning = null)
        {
            var built = _rows.Upsert(row, conflictColumns, action, sets, returning);
            return (CompileWrite(built.Tree).Text, built.Bound);
        }

        [RequiresCapability(Capability.Upsert)]
        public async Task<List<object?[]>> UpsertAsync(
            Row<T> row,
            IReadOnlyList<Expression<Func<T, object?>>> conflictColumns,
            OnConflict action,
            IReadOnlyList<UpsertSet<T>>? sets = null,
            IReadOnlyList<Expression<Func<T, object?>>>? returning = null)
        {
            var statement = CompileUpsert(row, conflictColumns, action, sets, returning);
            return await _exec.UpsertAsync(
                statement, returning?.Count ?? 0, _writes.RefusesSoftDeletedConflict(action, sets?.Count ?? 0));
        }

        public Statement CompileUpdateReturning(IReadOnlyList<Expression<Func<T, object?>>> returning) =>
            CompileUpdateReturningCore(_rows.Registered(returning));

        public string RenderUpdateReturning(IReadOnlyList<Expression<Func<T, object?>>> returning) =>
            CompileUpdateReturning(returning).Text;

        private Statement CompileUpdateReturningCore(IReadOnlyList<string> returning)
        {
            _compiler.RequireReturning("ids");
            if (_setClauses.Count == 0)
                throw new InvalidOperationException("UpdateReturningAsync needs at least one Set().");
            if (_where.Count == 0)
                throw new InvalidOperationException(
                    "UpdateReturningAsync requires a Where (refusing an unfiltered UPDATE).");
            return CompileQueryWrite("UpdateReturningAsync", new Update(
                new TableRef(_table), _setClauses.Assignments, WhereNode(), _writes.ReturningOf(returning)), _scope);
        }

        [RequiresCapability(Capability.Returning)]
        public async Task<List<object?[]>> UpdateReturningAsync(
            IReadOnlyList<Expression<Func<T, object?>>> returning) =>
            await _exec.ReturningAsync(CompileUpdateReturningCore(_rows.Registered(returning)), returning.Count);

        public Statement CompileDeleteReturning(IReadOnlyList<Expression<Func<T, object?>>> returning) =>
            CompileDeleteReturningCore(_rows.Registered(returning));

        public string RenderDeleteReturning(IReadOnlyList<Expression<Func<T, object?>>> returning) =>
            CompileDeleteReturning(returning).Text;

        private Statement CompileDeleteReturningCore(IReadOnlyList<string> returning)
        {
            _compiler.RequireReturning("rows");
            if (_where.Count == 0)
                throw new InvalidOperationException(
                    "DeleteReturningAsync requires a Where (refusing an unfiltered DELETE).");
            return CompileQueryWrite(
                "DeleteReturningAsync",
                _compiler.DeleteTree(WhereNode(), _writes.ReturningOf(returning)), _scope & ~QueryScope.IncludeDeleted);
        }

        [RequiresCapability(Capability.Returning)]
        public async Task<List<object?[]>> DeleteReturningAsync(
            IReadOnlyList<Expression<Func<T, object?>>> returning) =>
            await _exec.ReturningAsync(CompileDeleteReturningCore(_rows.Registered(returning)), returning.Count);

        public Query<T> Where(Expression<Func<T, bool>> predicate)
        {
            _where.Add(_translator.WherePredicate(predicate.Parameters[0], predicate.Body));
            return this;
        }

        public Query<T> WhereExists<TOther>(Expression<Func<T, TOther, bool>> predicate)
        {
            _where.Add(CorrelatedExists.Of(_state, _translator, typeof(TOther), predicate));
            return this;
        }

        public Query<T> Redact(Expression<Func<T, object?>> column)
        { Redaction.Hide(_state, _translator, column.Body); return this; }

        public Query<T> RedactWhen(Expression<Func<T, object?>> column, Expression<Func<T, bool>> when)
        { Redaction.HideWhen(_state, _translator, column.Body, when); return this; }

        public Query<T> OrderBy(Expression<Func<T, object?>> selector)
        { _select.ReplaceOrder(PlainOrder.Of(_translator.OrderColumnOf(selector.Body), false)); return this; }

        public Query<T> OrderByDescending(Expression<Func<T, object?>> selector)
        { _select.ReplaceOrder(PlainOrder.Of(_translator.OrderColumnOf(selector.Body), true)); return this; }

        public Query<T> ThenBy(Expression<Func<T, object?>> selector)
        { _select.AddOrder(PlainOrder.Of(_translator.OrderColumnOf(selector.Body), false)); return this; }

        public Query<T> ThenByDescending(Expression<Func<T, object?>> selector)
        { _select.AddOrder(PlainOrder.Of(_translator.OrderColumnOf(selector.Body), true)); return this; }
        public Query<T> Take(int n) { _select.Limit = n; return this; }
        public Query<T> Skip(int n) { _select.Offset = n; return this; }

        [RequiresCapability(Capability.RowLock)]
        public Query<T> ForUpdate()
        {
            _db.RequirePrimary(nameof(ForUpdate));
            RefuseCteLock();
            _locks.ForUpdate(LockWait.Wait);
            return this;
        }

        // FOR UPDATE NOWAIT (the database's lock error at once) or FOR UPDATE SKIP LOCKED (the rows nobody holds).
        [RequiresCapability(Capability.RowLock)]
        [RequiresCapability(Capability.RowLockWait)]
        public Query<T> ForUpdate(LockWait wait)
        {
            _db.RequirePrimary(nameof(ForUpdate));
            RefuseCteLock();
            _locks.ForUpdate(wait);
            return this;
        }

        [RequiresCapability(Capability.RowLock)]
        [RequiresCapability(Capability.KeyPreservingRowLock)]
        public Query<T> ForNoKeyUpdate()
        {
            _db.RequirePrimary(nameof(ForNoKeyUpdate));
            RefuseCteLock();
            _locks.ForNoKeyUpdate(LockWait.Wait);
            return this;
        }

        [RequiresCapability(Capability.RowLock)]
        [RequiresCapability(Capability.KeyPreservingRowLock)]
        [RequiresCapability(Capability.RowLockWait)]
        public Query<T> ForNoKeyUpdate(LockWait wait)
        {
            _db.RequirePrimary(nameof(ForNoKeyUpdate));
            RefuseCteLock();
            _locks.ForNoKeyUpdate(wait);
            return this;
        }

        // A row lock on a read of a common table expression locks nothing (PostgreSQL leaves the rows a WITH query
        // read unlocked), so the read that needs the lock is refused instead of served unlocked.
        private void RefuseCteLock()
        {
            if (_overCte)
                throw new InvalidOperationException(
                    "a read of a common table expression takes no row lock; lock the rows by their keys in a query "
                    + "over the table. Nothing was executed.");
        }

        public Query<T> OrderByPredicate(Expression<Func<T, bool>> selector)
        { _select.ReplaceOrder(() => PlainOrder.Of(PredicateTerm(selector), false)); return this; }

        public Query<T> ThenByPredicate(Expression<Func<T, bool>> selector)
        { _select.AddOrder(() => PlainOrder.Of(PredicateTerm(selector), false)); return this; }

        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> OrderByMovedFieldNumberOrEpochMillis(
            Expression<Func<T, object?>> document, MovedFieldKey key, Expression<Func<T, object?>> timestamp)
        {
            _select.ReplaceOrder(_json.MovedFieldNumberOrEpochMillisOrderTerm(document, key, timestamp));
            return this;
        }

        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> OrderByJsonKey(
            Expression<Func<T, object?>> column, JsonKey key, bool descending, bool nullsFirst)
        { _select.ReplaceOrder(_json.KeyTerm(column, key, descending, nullsFirst)); return this; }

        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> ThenByJsonKey(
            Expression<Func<T, object?>> column, JsonKey key, bool descending, bool nullsFirst)
        { _select.AddOrder(_json.KeyTerm(column, key, descending, nullsFirst)); return this; }

        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> OrderByJsonKeyOf<TOther>(
            Expression<Func<T, TOther, bool>> correlation,
            Expression<Func<TOther, object?>> column,
            JsonKeyOrdering ordering)
        {
            _select.ReplaceOrder(() => _json.KeyOfTerm(typeof(TOther), correlation, column, ordering));
            return this;
        }

        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> ThenByJsonKeyOf<TOther>(
            Expression<Func<T, TOther, bool>> correlation,
            Expression<Func<TOther, object?>> column,
            JsonKeyOrdering ordering)
        { _select.AddOrder(() => _json.KeyOfTerm(typeof(TOther), correlation, column, ordering)); return this; }

        private Node PredicateTerm(Expression<Func<T, bool>> selector) =>
            new Group(_translator.Predicate(selector.Parameters[0], selector.Body));

        public QueryStream<T> StreamAsync(CancellationToken ct = default) =>
            new(QueryStreamCapture.Entities(this), ct);

        public QueryStream<TOut> StreamProjectAsync<TOut>(IReadOnlyList<Expression<Func<T, object?>>> columns,
            Func<DbDataReader, TOut> map, CancellationToken ct = default) =>
            new(QueryStreamCapture.Project(this, columns, map), ct);

        public QueryStream<TOut> StreamProjectionAsync<TOut>(Func<DbDataReader, TOut> map,
            CancellationToken ct = default) => new(QueryStreamCapture.Projection(this, map), ct);

        public QueryStream<TCol> StreamColumnAsync<TCol>(Expression<Func<T, object?>> column,
            CancellationToken ct = default) => new(QueryStreamCapture.Column<T, TCol>(this, column), ct);

        internal Func<DbDataReader, T> StreamMap => _map;
        internal StreamBinding StreamBinding => new(_db.DataSource, _db.Provider);
        internal StreamBorrowed? StreamBorrowed => _exec.StreamScope(_streamUnit);
        internal RowLock? StreamRowLock => _select.Build([], null).Lock;

        public Task<List<T>> ToListAsync() => QueryPolicyReads<T>.RowsAsync(this, _exec);

        public async Task<List<TOut>> ProjectAsync<TOut>(
            IReadOnlyList<Expression<Func<T, object?>>> columns,
            Func<DbDataReader, TOut> map) =>
            await _exec.RowsAsync(CompileProject(columns),
                GraphSaveOrigins.Wrap(OrphanReadOrigins.Wrap(map, true), true));

        public Statement CompileProject(IReadOnlyList<Expression<Func<T, object?>>> columns) =>
            CompileTree(BuildProject(columns));

        public string RenderProject(IReadOnlyList<Expression<Func<T, object?>>> columns) =>
            CompileProject(columns).Text;

        internal Select BuildProject(IReadOnlyList<Expression<Func<T, object?>>> columns)
        {
            if (columns.Count == 0)
                throw new InvalidOperationException("ProjectAsync needs at least one column.");
            return _select.Build(columns.Select(c => _translator.MaskedColumnOf(c.Body)).ToList(), WhereNode()) with { Scope = OwnScope };
        }

        public Query<T> ProjectColumn(Expression<Func<T, object?>> column)
        { _projection.Add(_translator.MaskedColumnOf(column.Body)); return this; }

        public Query<T> ProjectPredicate(Expression<Func<T, bool>> predicate)
        { _projection.Add(PredicateTerm(predicate)); return this; }

        public Statement CompileProjection() => CompileTree(BuildProjection());

        public string RenderProjection() => CompileProjection().Text;

        internal Select BuildProjection()
        {
            if (_projection.Count == 0)
                throw new InvalidOperationException(
                    "ProjectionAsync needs at least one ProjectColumn/ProjectPredicate term.");
            return _select.Build(_projection, WhereNode()) with { Scope = OwnScope };
        }

        public async Task<List<TOut>> ProjectionAsync<TOut>(Func<DbDataReader, TOut> map) =>
            await _exec.RowsAsync(CompileProjection(),
                GraphSaveOrigins.Wrap(OrphanReadOrigins.Wrap(map, true), true));

        public Task<T?> FirstOrDefaultAsync() => QueryPolicyReads<T>.FirstAsync(this, _exec);

        public async Task<long> CountAsync()
        {
            RefuseClauses("CountAsync", ClauseRule.Aggregate);
            return await CountRowsAsync();
        }

        private async Task<long> CountRowsAsync()
        {
            var tree = new Select([new Call(Fn.Count, [new Star()])], new TableRef(_table), WhereNode(),
                With: _select.Tables.With);
            return (long)(await _exec.ScalarAsync(CompileTree(tree)) ?? 0L);
        }

        public async Task<long> SumAsync(Expression<Func<T, object?>> column)
        {
            LongSum.Require(column.Body);
            RefuseClauses("SumAsync", ClauseRule.Aggregate);
            var sum = new Call(Fn.Sum, [_translator.ColumnOf(column.Body)]);
            var tree = new Select([new Call(Fn.Coalesce, [sum, new IntLit(0)])], new TableRef(_table), WhereNode(),
                With: _select.Tables.With);
            return System.Convert.ToInt64(await _exec.ScalarAsync(CompileTree(tree)) ?? 0L);
        }

        internal Select BuildScalar(Expression<Func<T, object?>> column) =>
            _select.BuildScalar([_translator.MaskedColumnOf(column.Body)], WhereNode());

        public Statement CompileScalar(Expression<Func<T, object?>> column) => CompileTree(BuildScalar(column));

        public string RenderScalar(Expression<Func<T, object?>> column) => CompileScalar(column).Text;

        public async Task<TCol> ScalarAsync<TCol>(Expression<Func<T, object?>> column)
        {
            var v = await _exec.ScalarAsync(CompileScalar(column));
            return ScalarValue.To<TCol>(v, _table, _translator.ColumnNameOf(column.Body));
        }

        public async Task<bool> AnyAsync()
        {
            RefuseClauses("AnyAsync", ClauseRule.Aggregate);
            return await CountRowsAsync() > 0;
        }

        public Query<T> AggregateCount()
        { _aggregates.AddCount(); return this; }

        public Query<T> AggregateCountDistinct(Expression<Func<T, object?>> column)
        { _aggregates.AddCountDistinct(column.Body); return this; }

        public Query<T> AggregateSum(Expression<Func<T, object?>> column)
        { _aggregates.AddSum(column.Body); return this; }

        public Query<T> AggregateMin(Expression<Func<T, object?>> column)
        { _aggregates.AddMin(column.Body); return this; }

        public Query<T> AggregateMax(Expression<Func<T, object?>> column)
        { _aggregates.AddMax(column.Body); return this; }

        public Query<T> AggregateAvg(Expression<Func<T, object?>> column)
        { _aggregates.AddAvg(column.Body); return this; }

        public Query<T> AggregateAvgDecimal(Expression<Func<T, object?>> column, int scale)
        { _aggregates.AddAvgDecimal(column.Body, scale); return this; }

        [RequiresCapability(Capability.AggregateFilter)]
        public Query<T> AggregateCountWhere(Expression<Func<T, bool>> filter)
        { _aggregates.AddCountWhere(filter); return this; }

        public Statement CompileAggregates() => CompileTree(BuildAggregates());

        public string RenderAggregates() => CompileAggregates().Text;

        internal Select BuildAggregates()
        {
            if (_aggregates.Count == 0)
                throw new InvalidOperationException("AggregatesAsync needs at least one aggregate term.");
            RefuseClauses("AggregatesAsync", ClauseRule.Aggregate);
            return new Select(_aggregates.Terms, new TableRef(_table), WhereNode(), With: _select.Tables.With);
        }

        public async Task<object?[]> AggregatesAsync() =>
            _aggregates.Exact(await _exec.AggregateRowAsync(CompileAggregates(), _aggregates.Count));

        public Grouping<T, TKey> GroupBy<TKey>(Expression<Func<T, TKey>> key) =>
            new(Host(), GroupKeys.Of(_translator, key.Body), r => r.Read<TKey>(0));

        public Grouping<T, (TFirst, TSecond)> GroupBy<TFirst, TSecond>(
            Expression<Func<T, TFirst>> first, Expression<Func<T, TSecond>> second) =>
            new(Host(), GroupKeys.Of(_translator, first.Body, second.Body),
                r => (r.Read<TFirst>(0), r.Read<TSecond>(1)));

        public Grouping<T, (TFirst, TSecond, TThird)> GroupBy<TFirst, TSecond, TThird>(
            Expression<Func<T, TFirst>> first,
            Expression<Func<T, TSecond>> second,
            Expression<Func<T, TThird>> third) =>
            new(Host(),
                GroupKeys.Of(_translator, first.Body, second.Body, third.Body),
                r => (r.Read<TFirst>(0), r.Read<TSecond>(1), r.Read<TThird>(2)));

        private GroupingHost Host()
        {
            RefuseClauses("GroupBy", ClauseRule.Grouping);
            return new(_translator, _state, _exec, _db.Provider, _table, () => WhereNode(),
                () => RefuseClauses("GroupBy", ClauseRule.Grouping), () => _select.Tables.With);
        }

        // The rows above the anchor row: its parent, that row's parent, and so on to the root, nearest first. Where
        // filters the rows returned; the walk itself follows the parent column through every row. A row with no
        // parent ends the walk; a hierarchy deeper than maxDepth, or a cycle, is refused.
        [RequiresCapability(Capability.CommonTableExpression)]
        public async Task<List<T>> AncestorsAsync(Expression<Func<T, object?>> parentKey, object anchorKey,
            bool includeSelf = false, int maxDepth = HierarchyStatement.DefaultMaxDepth) =>
            await HierarchyAsync(Hierarchy("AncestorsAsync", parentKey, true, includeSelf, maxDepth), anchorKey);

        // The rows below the anchor row, level by level: depth 1 is its children, then their children; within a
        // level by key.
        [RequiresCapability(Capability.CommonTableExpression)]
        public async Task<List<T>> DescendantsAsync(Expression<Func<T, object?>> parentKey, object anchorKey,
            bool includeSelf = false, int maxDepth = HierarchyStatement.DefaultMaxDepth) =>
            await HierarchyAsync(Hierarchy("DescendantsAsync", parentKey, false, includeSelf, maxDepth), anchorKey);

        public Statement CompileAncestors(Expression<Func<T, object?>> parentKey, object anchorKey,
            bool includeSelf = false, int maxDepth = HierarchyStatement.DefaultMaxDepth) =>
            CompileHierarchy(Hierarchy("AncestorsAsync", parentKey, true, includeSelf, maxDepth), anchorKey);

        public Statement CompileDescendants(Expression<Func<T, object?>> parentKey, object anchorKey,
            bool includeSelf = false, int maxDepth = HierarchyStatement.DefaultMaxDepth) =>
            CompileHierarchy(Hierarchy("DescendantsAsync", parentKey, false, includeSelf, maxDepth), anchorKey);

        private HierarchyStatement.Shape Hierarchy(
            string operation, Expression<Func<T, object?>> parentKey, bool ancestors, bool includeSelf, int maxDepth)
        {
            ArgumentNullException.ThrowIfNull(parentKey);
            ArgumentOutOfRangeException.ThrowIfLessThan(maxDepth, 1);
            RefuseClauses(operation, ClauseRule.Hierarchy);
            var key = OrmMeta.ReadDescriptor(typeof(T))?.SoleKey
                ?? throw new InvalidOperationException(
                    $"{operation} walks {typeof(T).Name} by its key, and {typeof(T).Name} has no single [Key] column.");
            if (PolicyReadHooks<T>.Rows is not null)
                throw new InvalidOperationException(
                    $"{operation} reads rows without the relation-loading policy registered for {typeof(T).Name}; "
                    + "read the keys with it and load the rows through ToListAsync. Nothing was executed.");
            if (_state.Footprint.Mentions(HierarchyStatement.Name))
                throw new InvalidOperationException(
                    $"{operation} names its walk {HierarchyStatement.Name}, and this query reads a table of that name, "
                    + "which the walk would hide. Nothing was executed.");
            return new(_table, key.Column, _translator.ColumnNameOf(parentKey.Body), ancestors, includeSelf, maxDepth,
                OrmMeta.Get(typeof(T)).Columns);
        }

        private Statement CompileHierarchy(HierarchyStatement.Shape shape, object anchorKey)
        {
            ArgumentNullException.ThrowIfNull(anchorKey);
            var anchor = new Param(_state.ParamBase + _params.Count, anchorKey);
            var tree = HierarchyStatement.Build(
                shape, anchor, SelectedColumns(), WhereNode()?.Terms ?? NodeList.Empty, _select.Tables.Tables, _scope);
            return CompileTree(tree);
        }

        private async Task<List<T>> HierarchyAsync(HierarchyStatement.Shape shape, object anchorKey)
        {
            var map = OneToOneReadMap.Wrap(_map, _state.Redactions.Count != 0);
            var rows = await _exec.RowsAsync(CompileHierarchy(shape, anchorKey),
                // The walk's depth is the last column, whatever name it was given.
                r => (map(r), Convert.ToInt64(r.GetValue(r.FieldCount - 1),
                    System.Globalization.CultureInfo.InvariantCulture)));
            return HierarchyStatement.Checked(rows, shape);
        }

        public Query<T> WhereIn<TOther>(
            Expression<Func<T, object?>> column,
            Func<Query<TOther>, Query<TOther>> build,
            Expression<Func<TOther, object?>> selected)
        {
            var sub = new Query<TOther>(
                _db,
                _ => throw new NotSupportedException("A WhereIn subquery projects columns and never maps rows."));
            sub._state.ParamBase = _state.ParamBase + _params.Count;
            var built = build(sub);
            if (!ReferenceEquals(built, sub))
                throw new InvalidOperationException(
                    "A WhereIn builder must return the query instance it was given.");
            var query = sub.BuildProject(new[] { selected });
            var target = _translator.InOperand(column.Parameters[0], column.Body);
            _state.Footprint.Merge(sub._state.Footprint);
            _where.Add(new InSubquery(target, query));
            _params.AddRange(sub._params);
            return this;
        }

        // column IN (SELECT selected FROM cte), with WITH cte AS (...) in front of the statement.
        [RequiresCapability(Capability.CommonTableExpression)]
        public Query<T> WhereIn<TOther>(
            Expression<Func<T, object?>> column, Cte<TOther> cte, Expression<Func<TOther, object?>> selected)
        {
            ArgumentNullException.ThrowIfNull(cte);
            var query = Query<TOther>.Over(_db, cte, attach: false).BuildProject(new[] { selected });
            var target = _translator.InOperand(column.Parameters[0], column.Body);
            _select.Tables.Attach(cte, _state);
            _where.Add(new InSubquery(target, query));
            return this;
        }

        // column IN (SELECT column FROM cte): the same column on both sides.
        [RequiresCapability(Capability.CommonTableExpression)]
        public Query<T> WhereIn(Expression<Func<T, object?>> column, Cte<T> cte) => WhereIn(column, cte, column);

        public Statement CompileInsertMany(IReadOnlyList<Row<T>> rows) =>
            CompileWrite(_rows.InsertMany(rows).Tree);

        public (string Sql, List<object?> Parameters) RenderInsertMany(IReadOnlyList<Row<T>> rows)
        {
            var built = _rows.InsertMany(rows);
            return (CompileWrite(built.Tree).Text, built.Bound);
        }

        public async Task<int> InsertManyAsync(IReadOnlyList<Row<T>> rows)
        {
            var chunks = _rows.InsertChunks(rows, _state.MaxBindParameters);
            return await _exec.InsertManyAsync(chunks.Select(chunk => CompileWrite(chunk.Tree)).ToList());
        }

        public Query<T> Set(Expression<Func<T, object?>> column, object? value)
        { _set.Value(column.Body, value); return this; }

        public Query<T> SetNow(Expression<Func<T, object?>> column)
        { _set.Now(column.Body); return this; }

        public Query<T> SetCoalesce(Expression<Func<T, object?>> column, object? value)
        { _set.CoalesceValue(column.Body, value); return this; }

        [RequiresCapability(Capability.IntervalArithmetic)]
        public Query<T> SetNowPlusMinutes(Expression<Func<T, object?>> column, int minutes)
        { _set.NowPlusMinutes(column.Body, minutes); return this; }

        public Query<T> SetIncrement(Expression<Func<T, object?>> column, int amount)
        { _set.Increment(column.Body, amount); return this; }

        public Query<T> SetColumn(Expression<Func<T, object?>> column, Expression<Func<T, object?>> source)
        { _set.FromColumn(column.Body, source.Body); return this; }

        public Query<T> SetPredicate(Expression<Func<T, object?>> column, Expression<Func<T, bool>> value)
        { _set.FromPredicate(column.Body, value); return this; }

        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> SetJsonMerge(Expression<Func<T, object?>> document, Jsonb patch)
        {
            _json.Merge(document, patch);
            return this;
        }

        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> SetJsonRemoveThenMerge(
            Expression<Func<T, object?>> document,
            IReadOnlyList<MovedFieldKey> clearedKeys,
            IReadOnlyList<MovedFieldKey> setKeys,
            Jsonb patch)
        {
            _json.RemoveThenMerge(document, clearedKeys, setKeys, patch);
            return this;
        }

        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> SetJsonMemberIncrement(
            Expression<Func<T, object?>> document, MovedFieldKey key, int amount)
        {
            _json.MemberIncrement(document, key, amount);
            return this;
        }

        /// <summary>
        /// Sets one custom field of the entity's <see cref="CustomFields"/> column in one UPDATE, leaving every other
        /// key of the stored object as it is (a key another writer committed meanwhile survives). A null value removes
        /// the field; it is written <c>SetCustomField&lt;string&gt;(bag, name, null)</c>, because a bare null gives the
        /// compiler no type for the value (or use <see cref="RemoveCustomField"/>). The name matches
        /// [A-Za-z_][A-Za-z0-9_]{0,62} (ArgumentException otherwise); the value is one of the custom field value types
        /// (<see cref="CustomFieldException"/> otherwise). Like every update it needs a Where, and it is one key per
        /// column per statement.
        /// </summary>
        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> SetCustomField<TValue>(Expression<Func<T, CustomFields>> bag, string name, TValue? value)
        {
            if (bag is null) throw new ArgumentNullException(nameof(bag));
            CustomFieldNames.Require(name);
            var json = CustomFieldValues.Write(name, value);
            if (json is null) _json.RemoveCustomField(bag, name);
            else _json.SetCustomField(bag, name, json);
            return this;
        }

        /// <summary>
        /// Removes one custom field of the entity's <see cref="CustomFields"/> column in one UPDATE; the other keys are
        /// untouched.
        /// </summary>
        [RequiresCapability(Capability.JsonDocument)]
        public Query<T> RemoveCustomField(Expression<Func<T, CustomFields>> bag, string name)
        {
            if (bag is null) throw new ArgumentNullException(nameof(bag));
            CustomFieldNames.Require(name);
            _json.RemoveCustomField(bag, name);
            return this;
        }

        public Statement CompileUpdate()
        {
            if (_setClauses.Count == 0)
                throw new InvalidOperationException("UpdateAsync requires at least one Set/SetNow.");
            if (_where.Count == 0)
                throw new InvalidOperationException("UpdateAsync requires a Where (refusing an unfiltered UPDATE).");
            return CompileQueryWrite(
                "UpdateAsync", new Update(new TableRef(_table), _setClauses.Assignments, WhereNode()), _scope);
        }

        public string RenderUpdate() => CompileUpdate().Text;

        public async Task<int> UpdateAsync() =>
            await _exec.NonQueryAsync(CompileUpdate());

        public Statement CompileDelete()
        {
            if (_where.Count == 0)
                throw new InvalidOperationException("DeleteAsync requires a Where (refusing an unfiltered DELETE).");
            return CompileQueryWrite("DeleteAsync", _compiler.DeleteTree(WhereNode()), _scope & ~QueryScope.IncludeDeleted);
        }

        public string RenderDelete() => CompileDelete().Text;

        public async Task<int> DeleteAsync() =>
            await _exec.NonQueryAsync(CompileDelete());

        [EditorBrowsable(EditorBrowsableState.Never)]
        public Statement CompilePurge()
        {
            if (_where.Count == 0)
                throw new InvalidOperationException("PurgeAsync requires a Where (refusing an unfiltered DELETE).");
            return CompileQueryWrite("PurgeAsync", new Delete(new TableRef(_table), WhereNode()), _scope | QueryScope.IncludeDeleted);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public string RenderPurge() => CompilePurge().Text;

        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<int> PurgeAsync() =>
            await _exec.NonQueryAsync(CompilePurge());

        [EditorBrowsable(EditorBrowsableState.Never)]
        public Statement CompilePurge(IReadOnlyCollection<Guid> ids, Guid? tenantId) =>
            CompileWrite(_writes.PurgeByKey(ids, tenantId), QueryScope.IncludeDeleted | QueryScope.IncludeVersions);

        [EditorBrowsable(EditorBrowsableState.Never)]
        public string RenderPurge(IReadOnlyCollection<Guid> ids, Guid? tenantId) =>
            CompilePurge(ids, tenantId).Text;

        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<int> PurgeAsync(IReadOnlyCollection<Guid> ids, Guid? tenantId) =>
            await _exec.NonQueryAsync(CompilePurge(ids, tenantId));

        [EditorBrowsable(EditorBrowsableState.Never)]
        public Statement CompileRestore(IReadOnlyCollection<Guid> ids, Guid? tenantId)
        {
            var tree = _writes.Restore(ids, tenantId);
            RefuseCteWrite();
            return _compiler.Restore(tree);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public string RenderRestore(IReadOnlyCollection<Guid> ids, Guid? tenantId) =>
            CompileRestore(ids, tenantId).Text;

        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<int> RestoreAsync(IReadOnlyCollection<Guid> ids, Guid? tenantId) =>
            await _exec.NonQueryAsync(CompileRestore(ids, tenantId));

        private Statement CompileWrite(Node tree, QueryScope scope = QueryScope.None)
        {
            RefuseCteWrite();
            return _compiler.Write(tree, scope);
        }

        private Statement CompileQueryWrite(string operation, Node tree, QueryScope scope)
        {
            RefuseCteWrite();
            RefuseVersionsOnWrite(operation);
            return _compiler.QueryWrite(operation, tree, scope);
        }

        private void RefuseVersionsOnWrite(string operation)
        {
            if ((_scope & QueryScope.IncludeVersions) != 0)
                throw new ArgumentException(
                    "IncludingVersions is a read switch: " + operation + " writes the current version and never an old one.",
                    nameof(operation));
        }

        private void RefuseCteWrite()
        {
            // A name anywhere in the statement, its own WITH or a WhereIn subquery's, makes it a read.
            if (_state.Footprint.Names)
                throw new InvalidOperationException(
                    "a query that reads a common table expression only reads; write by the keys it returns. "
                    + "Nothing was executed.");
        }

        private void RefuseClauses(string operation, ClauseRule rule) => ClauseGuard.Require(_select, operation, rule);

        public IReadOnlyList<object?> BoundParameters => _params;

        public IReadOnlyList<string> WhereClauses => WhereTerms.Select(_state.Text).ToList();

        public IReadOnlyList<Node> WhereTerms => _where;

        public void Bind(DbCommand cmd) => _exec.Bind(cmd);

        public Statement CompileSelect() => CompileTree(BuildSelect());

        public string RenderSelect() => CompileSelect().Text;

        internal static Query<T> Definition(ISqlProvider provider)
        {
            var query = new Query<T>(
                OrmContext.Detached(provider),
                static _ => throw new NotSupportedException("a view definition maps no rows"));
            query._state.Qualified = true;
            return query;
        }

        internal string SourceTable => _table;

        internal RenderState State => _state;

        internal PredicateTranslator Translator => _translator;

        internal Select BuildView(IEnumerable<Node> terms, NodeList? joins) =>
            _select.Build(terms, WhereNode()) with { Joins = joins };

        public ViewDefinition AsView<TView>(Action<ViewColumns<T, TView>> columns)
        {
            ArgumentNullException.ThrowIfNull(columns);
            var projection = ViewColumns<T, TView>.Define(this, columns);
            var (table, materialized) = OrmMeta.ViewEntry(typeof(TView));
            return new ViewDefinition(table, projection.Build()) { Materialized = materialized };
        }

        internal JoinInput JoinSnapshot()
        {
            if (_overCte || _select.Tables.Count != 0) throw new JoinReadException(JoinError.UnsupportedSource);
            return JoinInput.Of(GraphSnapshot, _state, StreamBorrowed, _aggregates.Count, _scope);
        }

        internal GraphQueryState<T> GraphSnapshot() => new(_db, BuildSelect(), _map)
        {
            Connection = _exec.GraphConnection,
            Transaction = _exec.GraphTransaction,
            Masks = new Dictionary<string, Node>(_state.Redactions),
            Unsupported = _projection.Count != 0,
            Scope = _scope,
        };

        internal GraphQueryState<T> GraphFirstSnapshot() => QueryPolicyReads<T>.FirstSnapshot(GraphSnapshot());

        internal Select BuildSelect() => _select.Build(SelectedColumns(), WhereNode()) with { Scope = OwnScope };

        private Statement CompileTree(Node tree) =>
            StatementCompiler.Compile(tree, _db.Provider, StatementKind.Read, _table, _scope, true);

        private IEnumerable<Node> SelectedColumns() => Redaction.Selected(_state, typeof(T));
    }
