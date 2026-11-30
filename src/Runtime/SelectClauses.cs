#nullable enable
using System;
using System.Collections.Generic;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

    internal sealed class SelectClauses
    {
        private readonly string _table;
        private readonly TableFootprint _footprint;
        private readonly List<Node> _orders = new List<Node>();
        private readonly List<string> _orderReads = new List<string>();
        private bool _rowLock;
        private bool _rowLockKeyPreserving;
        private LockWait _lockWait;

        internal SelectClauses(string table, TableFootprint? footprint = null)
        {
            _table = table;
            _footprint = footprint ?? new TableFootprint();
        }

        private int? _limit;
        private int? _offset;

        internal int? Limit { get => _limit; set => _limit = value is int n ? NonNegative(n, "Take") : null; }

        internal int? Offset { get => _offset; set => _offset = value is int n ? NonNegative(n, "Skip") : null; }

        // ORML-62: a negative count is refused where it is written. LIMIT -1 is an error on PostgreSQL and means
        // "no limit" on SQLite, so one text would read two ways.
        internal static int NonNegative(int count, string method) => count >= 0
            ? count
            : throw new ArgumentOutOfRangeException(
                "n", count, method + " takes a count of zero or more; a negative count is refused on every provider.");

        internal void ReplaceOrder(Node term)
        {
            ReleaseOrderReads();
            _orders.Clear();
            _orders.Add(term);
        }

        // The term is built here, so the tables it reads belong to the ordering and leave with it. It is built first: a
        // term that fails leaves the earlier ordering and its reads as they were, and one that reads a table the old
        // ordering read counts it twice before the old read is given back.
        internal void ReplaceOrder(Func<Node> term)
        {
            var built = _footprint.Recording(term, out var reads);
            ReleaseOrderReads();
            _orders.Clear();
            _orders.Add(built);
            _orderReads.AddRange(reads);
        }

        internal void AddOrder(Node term) => _orders.Add(term);

        internal void AddOrder(Func<Node> term)
        {
            _orders.Add(_footprint.Recording(term, out var reads));
            _orderReads.AddRange(reads);
        }

        private void ReleaseOrderReads()
        {
            _footprint.Release(_orderReads);
            _orderReads.Clear();
        }

        internal CommonTableClauses Tables { get; } = new();

        // ORML-233: the last lock call decides; it replaces the strength and the wait policy of any earlier one.
        internal void LockRows(LockWait wait = LockWait.Wait)
        {
            _rowLock = true;
            _rowLockKeyPreserving = false;
            _lockWait = wait;
        }

        internal void LockRowsKeyPreserving(LockWait wait = LockWait.Wait)
        {
            _rowLock = true;
            _rowLockKeyPreserving = true;
            _lockWait = wait;
        }

        internal QueryClauses Present =>
            (Limit is null ? QueryClauses.None : QueryClauses.Take)
            | (Offset is null ? QueryClauses.None : QueryClauses.Skip)
            | (_orders.Count == 0 ? QueryClauses.None : QueryClauses.OrderBy)
            | (_rowLock ? QueryClauses.RowLock : QueryClauses.None);

        internal Select Build(IEnumerable<Node> columns, Where? where) =>
            Compose(columns, where, Limit, lockRows: true);

        internal Select BuildScalar(IEnumerable<Node> columns, Where? where)
        {
            ClauseGuard.Require(this, "ScalarAsync", ClauseRule.Scalar);
            return BuildFirst(columns, where);
        }

        internal Select BuildFirst(IEnumerable<Node> columns, Where? where, bool lockRows = false) =>
            Compose(columns, where, Limit is int limit ? Math.Min(1, limit) : 1, lockRows);

        private Select Compose(IEnumerable<Node> columns, Where? where, int? limit, bool lockRows) =>
            new Select(
                NodeList.Of(columns),
                new TableRef(_table),
                where,
                _orders.Count > 0 ? new OrderBy(NodeList.Of(_orders)) : null,
                limit is int rows ? new Nodes.Limit(rows) : null,
                Offset is int offset ? new Nodes.Offset(offset) : null,
                lockRows && _rowLock
                    ? new RowLock(_rowLockKeyPreserving ? RowLockStrength.KeyPreserving : RowLockStrength.Update,
                        _lockWait)
                    : null,
                With: Tables.With);
    }
