# Queries

[Documentation](README.md)

Start with the `Note` entity and open database from the [quickstart](quickstart.md).

## Build and run a query

A query is a builder: `Where`, `Take`, `Skip`, `OrderBy`, `ForUpdate`, `IncludingDeleted` and the other builder methods
change the query and return it, while terminals (`ToListAsync`, `FirstOrDefaultAsync`, `CountAsync`, `UpdateAsync` and
the other `Compile*`, `Render*` and `*Async` calls) never change it, so one query can feed several terminals; a query is
not thread-safe. `FirstOrDefaultAsync` reads at most the smaller of one and `Take` rows, so after `Take(0)` it returns
null.

## Stream rows

`StreamAsync`, `StreamProjectAsync`, `StreamProjectionAsync`, and `StreamColumnAsync` return cold row streams with
zero ORM read-ahead. See [streaming query rows](streaming.md) for capture, cancellation, borrowed transactions, and
the typed `Completion` check required to establish early cleanup success.

## Paging and ordering: which terminals take them

`Take`, `Skip` and the `OrderBy` family (`OrderBy`, `ThenBy`, `OrderByPredicate`, the JSON-key orders) shape the
rows a query reads. What a terminal does with them depends on what it is:

- Reads that return rows (`ToListAsync`, `ProjectAsync`, `ProjectionAsync`, `FirstOrDefaultAsync`, and the four stream
  terminals) honour all three.
- `ScalarAsync` reads the column of the first row of the order: it honours `OrderBy`/`ThenBy` and `Skip`, and a
  `Take(n)` counts as at most one row, so `Take(0)` reads no row and gives the default value.
- Writes (`UpdateAsync`, `DeleteAsync`, `UpdateReturningAsync`, `DeleteReturningAsync`, and the hidden `PurgeAsync()`)
  refuse a query that carries `Take`, `Skip` or any order, with an `InvalidOperationException` that names the
  operation and every such clause. Nothing is executed and no row changes, on a `[SoftDelete]` entity too. A write
  affects every row that matches `Where`, and PostgreSQL has no `LIMIT` on `UPDATE` or `DELETE`, so a page of rows
  cannot be written without naming them.
- Aggregates (`CountAsync`, `AnyAsync`, `SumAsync`, `AggregatesAsync` and its `Compile`/`Render` forms) refuse `Take`
  and `Skip` the same way. An order alone is allowed and changes nothing.
- `GroupBy(...)` refuses a `Take`, `Skip` or order already set on the query, and a clause added to the query after
  `GroupBy` is refused when the grouping is compiled or run. Put them on the grouping, whose own `Take`, `Skip`,
  `OrderBy` and `OrderByKey` work.
## Lock rows in a unit of work

- A row lock (`ForUpdate`, `ForNoKeyUpdate`) is taken by the reads that return rows (`ToListAsync`, `ProjectAsync`,
  `ProjectionAsync`, `FirstOrDefaultAsync`, and the four stream terminals). Every other terminal refuses a query that
  carries one, with an `InvalidOperationException` that names the operation and the lock: `CountAsync`, `AnyAsync`,
  `SumAsync`, `AggregatesAsync` and its `Compile`/`Render` forms, `ScalarAsync` and its `Compile`/`Render` forms, `GroupBy(...)`,
  and the writes. They return no row to lock or lock the rows they change by themselves, so the lock was dropped
  without a word before. Read the rows with the lock in a unit of work, then count, sum or write by their keys.

Of several lock calls on one query the last one decides, and nothing of an earlier call, neither its strength nor its
wait, is kept: `ForNoKeyUpdate(LockWait.SkipLocked).ForUpdate(LockWait.NoWait)` is `FOR UPDATE NOWAIT`.

Streaming row locks also require a captured caller transaction and native support for the requested lock. See
[connections, transactions, and locks](streaming.md#connections-transactions-and-locks); SQLite buffered emulation
does not satisfy this streaming requirement.

### Do not wait for a locked row

`ForUpdate(LockWait.NoWait)` and `ForUpdate(LockWait.SkipLocked)` (and the same on `ForNoKeyUpdate`) say what the read
does when another transaction holds one of its rows. `NoWait` fails at once with the database's own lock error
(PostgreSQL `55P03`, `lock_not_available`, a `PostgresException`); the transaction is then aborted and the caller rolls
it back. `SkipLocked` leaves the locked rows out of the result, the usual shape of a work queue:

```csharp
await using var work = await UnitOfWork.BeginAsync(db);
var next = await JobOrm.Query(db).On(work).Where(j => j.State == "ready").OrderBy(j => j.Id).Take(10)
    .ForUpdate(LockWait.SkipLocked).ToListAsync();
```

`ForUpdate()` and `LockWait.Wait` wait as before. The capability is `RowLockWait`: Native on PostgreSQL, None on
SQLite, which has no row locks of its own; there the call throws `CapabilityNotSupportedException` before anything runs.

The [row-lock wait demo](../demo/RowLockWaitDemo.cs) holds one PostgreSQL row in a separate transaction and checks
both the native error and the unlocked subset. On SQLite it checks both refusals and the default read.
See the [JIT and NativeAOT commands](../demo/README.md#run-the-query-chapters-with-jit-or-nativeaot).

## Name a read: common table expressions

`AsCte(name)` names a query's rows, filters and bound values as they stand; a later change to the query does not reach
the name. Read it like a table with `db.Query(cte)`, or filter by it with `WhereIn`. The statement is one
`WITH name AS (...) SELECT ...`; the parameters of the definition and of the reader never share a slot.

The [named-read and hierarchy demo](../demo/Hierarchy.cs) checks the result of a CTE and both directions of a tree walk.

```csharp
var open = ItemOrm.Query(db).Where(i => i.Closed == null).AsCte("open_items");
var urgent = await db.Query(open).Where(i => i.Priority > 2).OrderBy(i => i.Id).ToListAsync();
var owners = await UserOrm.Query(db).WhereIn(u => u.Id, open, i => i.OwnerId).ToListAsync();
```

- `WhereIn(column, cte)` reads the same column from a named read of the same type; `WhereIn(column, cte, selected)`
  reads `selected` from a named read of another type.
- Several named reads may serve one query. A named read made from a query over another named read carries its own
  definition.
- A name must not hide a table: a name equal to a table the statement reads anywhere (the reading query, a `WhereIn`
  subquery, a correlated filter, another definition, a `Join` of a view defined from the query) is refused, since that
  read would return the named rows instead. So are two different named reads of one name and `orm_hierarchy`, the name
  the tree reads give their walk. Names are compared ignoring case, as SQLite does. `AsCte` throws an
  `ArgumentException` for `orm_hierarchy` and for a table the named query reads itself; joining reads throws an
  `InvalidOperationException`. Both happen as the query is composed, before anything runs. `db.Query(cte)` reads the
  name itself and is not a read of a table of that name, and a filter refused as it was added reads nothing. A name
  longer than the provider keeps (63 bytes on PostgreSQL, which would cut it and could then hide a table) is refused
  by `AsCte` with an `IdentifierTooLongException`.
- Every read terminal works over a named read (rows, projections, scalar, count, sum, aggregates, `GroupBy`). Writes
  (also when only a `WhereIn` subquery reads a named read), row locks and joined reads refuse a query that reads one
  (PostgreSQL would not lock rows read through `WITH`); write or lock by the keys it returns. A named read belongs to
  its provider. A query with `Redact` cannot be named. An entity with a relation-loading policy reads through the
  policy, which refuses a named read.
- The capability is `CommonTableExpression`, Native on PostgreSQL and SQLite.

## Walk a tree: ancestors and descendants

A tree stored as one nullable parent column is read whole in one `WITH RECURSIVE` statement, on the database's own
recursion. The entity needs a single `[Key]`.

```csharp
var below = await CategoryOrm.Query(db).DescendantsAsync(c => c.ParentId, rootId);
var path = await CategoryOrm.Query(db).AncestorsAsync(c => c.ParentId, leafId, includeSelf: true);
```

- The rows come by depth (1 is the children, or the parent), then by key. `includeSelf` puts the anchor first at
  depth 0. A missing anchor, a root's ancestors and a leaf's descendants are empty lists.
- `Where` filters the rows returned; the walk itself follows every row. `Take`, `Skip`, an order and a row lock are
  refused, because the read has its own order and returns the whole lineage or subtree. An entity with a
  relation-loading policy is refused, since the read would not load its relations.
- `maxDepth` (1000 unless given) bounds the walk. A tree deeper than that, or a cycle in the parent column, is refused
  with an `InvalidOperationException` instead of a cut-short result.
- The walk is named `orm_hierarchy` in the statement, so a tree read over a query that reads a table of that name is
  refused before anything runs.
- `CompileAncestors` and `CompileDescendants` return the statement. The capability is `CommonTableExpression`.
## Isolation level of a unit of work

`UnitOfWork.BeginAsync(context, IsolationLevel.Serializable)` begins the unit with that level, as the driver takes it.
A level the provider would run as another level is refused with `CapabilityNotSupportedException` before a connection
opens (see `TransactionIsolation` in the [capability matrix](providers.md#capability-matrix)); `BeginAsync(context)`
keeps the provider's default.

The [connection demo](../demo/ConnectionDemo.cs) verifies the level inside a real transaction and checks the
unsupported-level refusal on both providers. [Run the connections chapter](../demo/README.md#try-transaction-isolation-and-replica-reads).

## Reads from a replica

With `ReplicaConnectionString` set (PostgreSQL), `context.ForReads()` is a context whose plain queries run on the
replica. Writes (the generated entity writes included), schema changes and migrations, `ForUpdate`/`ForNoKeyUpdate`,
units of work, advisory session locks on its data source and `Maintenance` through it are refused before a connection
opens, and a refused delete runs no `BeforeDelete` hook. The replica may lag: read what you have just written through
`context` itself. An unavailable replica fails the read with the driver's error; nothing falls back to the primary or
retries.

The [connection demo](../demo/ConnectionDemo.cs) reads different rows for the same key on two PostgreSQL databases
and shows SQLite's replica configuration refusal. [Run the connections chapter](../demo/README.md#try-transaction-isolation-and-replica-reads).

## Ordering and NULL values

- Every plain order term (`OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `OrderByPredicate`,
  `ThenByPredicate`) says `NULLS LAST`, ascending and descending, on both providers, so `OrderBy(x => x.Due).Take(n)`
  reads the same rows on SQLite and on PostgreSQL. Before, SQLite put NULLs first in both directions and PostgreSQL
  last when ascending and first when descending. The grouped orders already said the same. There is no plain form for
  NULLs first. A PostgreSQL index serves such an order when its term states the same placement
  (`Nulls = NullsPlacement.Last` on the `[Index]`; a descending term is `DESC NULLS LAST`), a capability SQLite
  refuses by name (`IndexNullsOrdering`).

## Update or delete a limited set

To delete or update the first N rows, select their keys first and write by those keys:

```csharp
var ids = await NoteOrm.Query(db).Where(n => n.Stars < 3).OrderBy(n => n.Title).Take(100)
    .ProjectAsync([n => n.Id], r => r.GetGuid(0));
await NoteOrm.Query(db).Where(n => ids.Contains(n.Id)).DeleteAsync();
```

or filter the write with `WhereIn` over a subquery that carries the order and the `Take`, which deletes exactly the
first N rows of that order:

```csharp
await NoteOrm.Query(db)
    .WhereIn<Note>(n => n.Id, sub => sub.Where(n => n.Stars < 3).OrderBy(n => n.Title).Take(100), n => n.Id)
    .DeleteAsync();
```

A negative `Take` or `Skip` is an `ArgumentOutOfRangeException` at the call, on the query and on a grouping alike:
PostgreSQL rejects `LIMIT -1` and SQLite reads it as no limit, so the same query would mean two things. Zero is allowed.

## Read a single value

`ScalarAsync<TCol>` converts the value it reads the way the row mapper does, so the same call gives the same answer on
SQLite and on PostgreSQL. It reads int, long, short, byte and the other integral types (an integer that does not fit is
an `OverflowException`), float, double, decimal (the scale is kept), bool (a stored 0 or 1), Guid, DateTime (a stored
`Z` timestamp is read as UTC), DateOnly, an enum (the exact member name), `Jsonb` and string, each also as a nullable
type. It refuses a lossy or unknown conversion with an `InvalidCastException` that names the target and the type the
query returned and never the stored value: a fractional number into an integer, a double into a decimal, a number
into a string or an enum, an integer other than 0 and 1 into a bool, text that is not in the form the library writes,
and a type such as `DateTimeOffset`. A query that matches no row and a stored NULL both give `default(TCol)`; read a
nullable type to get `null`, and the two cannot be told apart. `ScalarAsync<object?>` returns the raw provider value,
which is provider-dependent by design: an integer column is a `long` on SQLite and an `int` on PostgreSQL.
