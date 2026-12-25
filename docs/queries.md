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
- Every read terminal works over a named read (rows, projections, scalar, count, sum, aggregates, `GroupBy`), except as
  the last limitation below says. Writes (also when only a `WhereIn` subquery reads a named read), row locks and joined
  reads refuse a query that reads one (PostgreSQL would not lock rows read through `WITH`); write or lock by the keys it
  returns. A named read belongs to its provider. A query with `Redact` cannot be named.
- A permanent limitation: a named read cannot be read as entities that have a relation-loading policy, or in a relation
  scope. The policy is not applied inside a named read. For a graph-registered entity with valid read options and scope,
  `ToListAsync` and `FirstOrDefaultAsync` over `db.Query(cte)`, with or without `RelationReadOptions`, throw a
  `GraphRequestException` with `Error` = `GraphRequestError.UnsupportedShape` before any statement reads rows. The
  message, with the CLR type name in place of `Item`, is: "Graph request refused: UnsupportedShape. A named read (CTE)
  cannot be read as Item entities, because a relation-loading policy or relation scope does not work inside a named
  read. Where the named read only filters, apply those filters to a query over the entity's own table."
  Instead, where the named read only filters, put those filters on a query over the entity's own table; that does not
  reproduce a limit or an order of the named read. Or filter the entity's own query by the named read with
  `WhereIn(x => x.Id, cte, x => x.Id)`, which reads through the policy; the named read only selects the keys, so order
  the reading query yourself.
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

## Change one custom field in one statement

`SetCustomField` and `RemoveCustomField` change one key of an entity's [custom fields](entities.md#custom-fields) column in one
`UPDATE`, with no read first, so a field another writer committed in the meantime survives (a whole-entity update replaces the
stored bag instead, last writer wins):

```csharp
await CustomerOrm.Query(db).Where(c => c.Id == id).SetCustomField(c => c.Fields, "seats", 30).UpdateAsync();
await CustomerOrm.Query(db).Where(c => c.Id == id).RemoveCustomField(c => c.Fields, "Tier").UpdateAsync();
```

- The first argument selects the `CustomFields` property (a property of any other type does not compile). The name follows the
  [field-name grammar](entities.md#custom-fields) and the value is one of the custom field value types; a bad name is an
  `ArgumentException` and an unsupported value a `CustomFieldException`, both before any statement, and
  [`ORMLITE059`](generator-diagnostics.md#entity-mapping) names an unsupported type at the call at build time.
- `SetCustomField` merges a one-key JSON object into the column, so the other keys are untouched; `SetCustomField<string>(name, null)` and
  `RemoveCustomField` remove the key (a bare `SetCustomField(name, null)` does not compile, `null` gives no type for the value; a JSON `null` is never stored), and removing a key that is not there changes nothing.
  Every name the grammar allows works, upper case and 63 characters included.
- Like every update it needs a `Where`. It sets one key of one column per statement: a second `SetCustomField`,
  `RemoveCustomField` or `Set` of the same column in the same query is an `InvalidOperationException`, and a JSON assignment
  is built last, after the other `Set` calls.
- The name and the value are bound parameters (the value inside a bound JSON patch), never statement text, and the statement
  is the library's own, so a context's `ExecuteAsync` runs it like any compiled query. No member takes SQL text.
- It needs the `JsonDocument` capability (`[RequiresCapability]`): a provider without it raises `CapabilityNotSupportedException`
  before any statement, and `ORMLITE016` names the call at build time.

## Filter and order on a custom field

Three markers of `Db` query the [custom fields](entities.md#custom-fields) of an entity with no JSON text, no key path and no
provider SQL in the application. They work in `Where` and, for the first, as the key of `OrderBy`, `OrderByDescending`,
`ThenBy` and `ThenByDescending`; there is no new `Query` method:

```csharp
await CustomerOrm.Query(db)
    .Where(c => Db.CustomField<int?>(c.Fields, "seats") >= 10 && Db.CustomFieldHas(c.Fields, "Tier"))
    .OrderByDescending(c => Db.CustomField<DateTimeOffset?>(c.Fields, "renewed"))
    .ThenBy(c => c.Name)
    .ToListAsync();
await CustomerOrm.Query(db).Where(c => Db.CustomFieldContains(c.Fields, "tags", "vip")).ToListAsync();
await CustomerOrm.Query(db).Where(c => Db.CustomField<string?>(c.Fields, "Tier") == null).ToListAsync();
```

- **`Db.CustomField<T>(fields, name)`** is the field as `T`, on either side of `==`, `!=`, `<`, `<=`, `>`, `>=` against a
  value or a captured variable (the operator is mirrored for `5 < Db.CustomField<int>(...)`), with `== null` and `!= null`,
  and as an order key. `T` picks the comparison: `int`, `long`, `decimal`, `double` by numeric value; `string`, `Guid`,
  `DateOnly` as text in byte order (the canonical text of a `Guid` and a `DateOnly` orders as the value does); `bool`
  (`false` before `true`); `DateTimeOffset` by the instant, whatever offset it was stored with. Write `T?` (`int?`) where the query says
  `== null`: `Db.CustomField<int>` is the same read, but the compiler types it as a plain `int`. Any other `T`
  (`IReadOnlyList<string>`, `JsonLiteValue`, `DateTime`, `float`, ...) is a `NotSupportedException` naming the marker and the
  comparable types before any statement, and [`ORMLITE060`](generator-diagnostics.md#entity-mapping) names it at build time.
  `Db.CustomField<bool>(c.Fields, "vip")` alone is a predicate, as a `bool` column is.
- C# has no `<` on a `string`, a `Guid` or a `bool`, so a range over them is the three-way compare against zero, on either
  side: `string.CompareOrdinal(Db.CustomField<string>(c.Fields, "Tier"), "m") < 0`,
  `Db.CustomField<Guid>(c.Fields, "owner").CompareTo(id) >= 0`. It means `field < "m"` and `field >= id`.
- **A field that is not a value of `T` is SQL `NULL`**: an absent key, a JSON `null`, and a stored value of another JSON kind
  (a string `"5"` where a number is queried, a boolean where a text is, a malformed date text where a moment is). It never
  matches a comparison, `== null` matches it and `!= null` does not, an order puts it last (`NULLS LAST`, ascending and descending), and
  no stored value, whatever it holds, makes the query fail. `!=` does not match a `NULL` row either, as for a nullable
  column (write `x == null || x != 5` for both). The same rows come back, in the same order, on PostgreSQL and on SQLite.
- **`Db.CustomFieldHas(fields, name)`** is true when the key is present and not JSON null, whatever it holds (`0`, `false`, `""`, `[]`
  and `{}` are present), and false otherwise, also under `!`.
- **`Db.CustomFieldContains(fields, name, value)`** is true when the field is a list of strings that holds `value`, and false
  for an absent field, a JSON `null` and a value that is not a list, so `!Db.CustomFieldContains(...)` selects exactly the
  other rows. A `null` value is an `ArgumentNullException`.
- **The name** follows the [field-name grammar](entities.md#custom-fields); a bad name is an `ArgumentException` before any
  statement, and `ORMLITE060` names a constant one at build time. It is written into the statement as a quoted literal, never as
  a parameter: the grammar holds no character that could close the literal, and the same literal is what a custom-field index
  expression carries, so an index can serve the query (SQLite never matches a bound parameter to an index, PostgreSQL only in a
  custom plan). The consequence is one statement text per distinct field name, as for the moved-field reads. **The value is
  always a bound parameter**, in the canonical text a custom field is stored in (`Guid` in lower case, `DateOnly` as
  `yyyy-MM-dd`, a moment converted to UTC), never statement text.
- A marker is valid in the `Where` predicate and in the order keys of a `Query<T>` and nowhere else: against another marker or
  a column, in an `Exists` or a `WhereExists`, a projection, an aggregate, a grouping, a `SET` value or a redaction
  condition it is a `NotSupportedException` naming the marker, before any statement. The first argument must be a
  `CustomFields` property of the entity being queried.
- The markers need the `JsonDocument` capability (`[RequiresCapability]`): a provider without it raises
  `CapabilityNotSupportedException` before any statement.
- Residuals: a `decimal` custom field is compared exactly on PostgreSQL (`numeric`) but as an IEEE double on SQLite, so a value with more
  than about 15 to 17 significant digits can compare equal to a neighbour there (stored `1` and `1.0000000000000000001`: `== 1.0000000000000000001m`
  matches both rows on SQLite and one on PostgreSQL, `> 1m` matches one on PostgreSQL and none on SQLite); the stored text itself is exact on both;
  a `Guid` or `DateOnly` another tool stored in another spelling (an upper-case `Guid`) compares as the text it is;
  a number past 2^53 compares as an IEEE double on SQLite ([JSON on SQLite](providers.md#differences-from-postgresql));
  `DateTimeOffset` compares at the microsecond (both providers round to it), and a text outside the format
  [custom fields](entities.md#custom-fields) writes (an offset beyond 14 hours, a leap second, a date without an offset) is no
  moment, so it reads as `NULL`.

## Read a single value

`ScalarAsync<TCol>` converts the value it reads the way the row mapper does, so the same call gives the same answer on
SQLite and on PostgreSQL. One exception is a decimal that `System.Decimal` cannot hold exactly: the SQLite row mapper
rounds it, and `ScalarAsync<decimal>` refuses it (`InvalidCastException` on SQLite, `OverflowException` on PostgreSQL).
It reads int, long, short, byte and the other integral types (an integer that does not fit is
an `OverflowException`), float, double, decimal (the scale is kept), bool (a stored 0 or 1), Guid, DateTime (a stored
`Z` timestamp is read as UTC), DateOnly, an enum (the exact member name), `Jsonb` and string, each also as a nullable
type. It refuses a lossy or unknown conversion with an `InvalidCastException` that names the target and the type the
query returned and never the stored value: a fractional number into an integer, a double into a decimal, a number
into a string or an enum, an integer other than 0 and 1 into a bool, text that is not in the form the library writes,
and a type such as `DateTimeOffset`. A query that matches no row and a stored NULL both give `default(TCol)`; read a
nullable type to get `null`, and the two cannot be told apart. `ScalarAsync<object?>` returns the raw provider value,
which is provider-dependent by design: an integer column is a `long` on SQLite and an `int` on PostgreSQL.

## Run a typed statement

`OrmContext` and `UnitOfWork` run a typed statement (a tree of `Nodes`, or a `Statement` the library compiled) with the
same six members, and none of them takes text:

```csharp
Task<int> ExecuteAsync(Node statement, CancellationToken ct = default)      // a write; the affected rows
Task<int> ExecuteAsync(Statement statement, CancellationToken ct = default)
Task<T> ScalarAsync<T>(Node statement, CancellationToken ct = default)      // the first value of the first row
Task<T> ScalarAsync<T>(Statement statement, CancellationToken ct = default)
Task<List<TRow>> RowsAsync<TRow>(Node statement, Func<DbDataReader, TRow> map, CancellationToken ct = default)
Task<List<TRow>> RowsAsync<TRow>(Statement statement, Func<DbDataReader, TRow> map, CancellationToken ct = default)
```

```csharp
var purge = new Delete(new TableRef("notes"), new Where([new Compare(CompareOp.Less, new ColumnRef("stars"), new Param(0, 3))]));
var removed = await db.ExecuteAsync(purge);

var statement = NoteOrm.Query(db).Where(n => n.Stars < 3).CompilePurge();
await using var unit = await UnitOfWork.BeginAsync(db);
removed = await unit.ExecuteAsync(statement);
await unit.CommitAsync();
```

`ExecuteAsync` takes a write and returns the number of rows it affected. `ScalarAsync<T>` converts the first column of the
first row as `Query<T>.ScalarAsync` does (see above): a stored NULL and no row both give `default(T)`. `RowsAsync` maps
every row with the function you give and returns a `List`. The last two also take a write that returns rows (an insert,
update or delete with a `Returning` clause); a write without one has no row to return.

**What may run.** The root of a `Node` is a `Select` (a read) or an `Insert`, `Update`, `Delete`, `InsertData` or
`DeleteData` (a write). Any other root, a schema change included, is refused by name (`CreateTable is not a data
statement; schema changes belong in a migration`): a schema change goes through a migration, which owns the lock, the
timeouts and the history. A `Statement` runs only when one of the library's own providers (`PostgresProvider`, `SqliteProvider`) compiled it for
the provider of the context or unit: the statements of `StatementCompiler.Compile` and of every `Query<T>.Compile...`
call (`CompileDelete`, `CompileUpdate`, `CompilePurge`, `CompileSelect` and the others) are runnable, and a `Statement`
built from text, edited with `with`, compiled from verbatim text, compiled as a different kind than its root, compiled
for the other provider, compiled by a provider that is not one of the library's, or compiled from a tree that the rules
below refuse is not.

No text of the caller enters through the arguments of these members: the statement is a tree of library nodes, and the
rule that keeps it so is made of four parts that are read over the whole tree, not only its root (the one text that a
statement can still carry is what the provider of your context writes, see "What the stamp vouches for"):

- **Only library nodes.** A node that is defined outside the Runtime assembly is refused where it stands
  (`... is defined outside the OrmLite runtime; a typed statement runs library nodes only`), whatever its `Children()`
  says: a node of your own, and a node of a provider (`PgName`, `PgDataLiteral`, `PgCast`, `PgCall`, `PgRelation`,
  `SqliteStored`, `SqlitePragma` and the others) write text as it is, so a typed statement does not run them. The
  provider's own nodes are not runnable through these members; a reviewed marker for them would be a separate change.
- **Only data nodes.** A node of the Runtime runs only when it is classified as a data node: the expression, query and
  write nodes, the nodes of a provider-realised form and `InsertData`, `DeleteData`, `DataRow`, `NamedParam`. Every other
  node, wherever it stands in the tree, is refused by name (`SessionLock is not a data node`): the schema nodes
  (`CreateTable`, `DropTable` and the rest), `Script`, `SessionLock`, the reconcile, history and maintenance nodes, and
  the nodes written as they stand (`RawSql` and `BareLit`, refused as `... is written as it stands, and a typed statement
  carries no text`). `Group(SessionLock(...))` inside a `Where` is refused like a `SessionLock` at the root. A node added
  later is refused until it is classified.
- **Plain names.** A name the serializer writes without quoting must be a plain name of letters, digits and underscores
  that does not start with a digit: an alias reference, a table alias, a bare table or column name, `Param.Alias` and
  `NamedParam.Parameter`. The bare names that stand in the text beside another word (an alias reference, a table alias, a
  bare table or column name) must also not be a reserved word of PostgreSQL or SQLite or a word that opens a statement
  (`AliasRef.Alias is a reserved word`), so is a `Star.Qualifier` the serializer writes bare (a lowercase plain name; any other qualifier is quoted) (`Star.Qualifier is a reserved word`), the owner of a `ColumnRef` is an `AliasRef` or a `TableRef` only, never a literal or an expression, which would run into the column name as one token such as `1.e2` (`ColumnRef.Owner is not a name node`), and `Select.Joins` takes `InnerJoin` and `LeftJoin` only (`Select.Joins takes
  joins only, not AliasRef`), because it is written as one join after the other with nothing between them. A name
  written through a quote (a column, a table, an `Aliased` alias, a collation, a string literal, the `Escape`
  character of a `Like` or an `ILike`) is escaped by the
  serializer and may hold anything but a NUL character (U+0000) or half of a surrogate pair (a lone surrogate): the
  serializer's writer refuses either with an `ArgumentException` (`ParamName` is `identifier` for a name and `value` for
  a literal; the writer knows no node member) that shows the code point and its place, before any command exists, on
  every route that writes a name or a literal. For a name it also shows up to 30 characters on each side, a control,
  format, line-separator or paragraph-separator character as `<U+XXXX>`; a refused string literal is a value,
  possibly a secret, and is
  not repeated. The reason: because the driver would send a lone surrogate as
  U+FFFD and name another object, and a NUL ends the text. Text with a whole surrogate pair (an emoji) is written as it
  is; a refused text is never rewritten, escaped or truncated; a bound parameter value is not statement text and is not
  checked, and the text of a node that carries statement text as it stands (`RawSql`, `BareLit` and the bare `Pg*` carriers) is
  written as built. The typed DDL route (`DdlCompiler.Validate` and `Compile`) refuses the same text with its own wording, which
  names the node and the kind. A name longer than the provider keeps (63 bytes in UTF-8 on PostgreSQL; an é is two bytes; SQLite states no
  limit) is refused with `IdentifierTooLongException`, naming the kind and the name, before any command exists, in the Node
  form and in `StatementCompiler.Compile`, because the server would cut it and address the object that starts with the
  same bytes: a `TableRef` table or alias, a `ColumnRef` column, an `AliasRef` or `Aliased` alias, a `CommonTable` name,
  the qualifier of a `Star`, the collation of an `OrderTerm`, the table and column of `InsertData` and `DeleteData`, and
  the target table of `UpdateData`, `DeleteDataWhere` and `InsertSelect`, whose name is a string member and not a
  child node. The message shows a control, format, line-separator or paragraph-separator character and a lone
  surrogate of the name as `<U+XXXX>` and never repeats it raw (`IdentifierTooLongException.Name` keeps the exact
  text). The longest name of the tree is the one named, found in the
  same walk that decides what the tree may do; a statement the library lowers from a migration is checked by the
  migration instead, and the soft-trash branches the library writes for itself (`SoftTrashBranch`, five quoted names from
  the descriptors) are not read by this rule because they are not a root that runs. A null where a node or a name is required is refused by owner and member
  (`Group holds a null node (Group.Inner)`, `AliasRef.Alias is null`).
- **What the tree does.** The kind of a statement is the kind of the whole tree, not of its root. A write anywhere in
  it (a data-modifying common table, `WITH d AS (DELETE ... RETURNING id) SELECT ...`, which PostgreSQL runs) makes it a
  write: `ExecuteAsync` takes it, a context from `ForReads()` refuses it, the writer gate is taken, its event is a
  write and a violation of a constraint is a `ConstraintViolationException`. A row lock or a named lock anywhere in it
  needs the primary database, as `Query<T>.ForUpdate()` does, and a context from `ForReads()` refuses it. A `Statement`
  from `StatementCompiler.Compile` runs as the kind the whole tree has: compiled as another kind it is not runnable.

**What the stamp vouches for.** `StatementCompiler.Compile` stamps a `Statement` as runnable when the tree it compiled
passes the rules above for the kind it was asked for and the provider that compiled it is one of the library's own. The
stamp is the dialect of that provider (PostgreSQL or SQLite), not the `Id` it reports: a dialect is something only the
library's providers can return, so a provider you implement yourself (`ISqlProvider`), whatever `Id` it reports,
compiles a `Statement` that is **not** runnable, and the `Statement` members of `OrmContext` and `UnitOfWork` refuse it
before a command exists (`the statement was not compiled by the library ...`). The stamp is written only where the
compiler writes the text, from the tree and the provider it is given, and it has no setter outside `Statement`; the
`InternalsVisibleTo` grants between the library's assemblies and its test assemblies name the key of the library, so an
assembly that is merely called like a friend (`Neemle.OrmLite.Tests`, `Neemle.OrmLite.Sqlite`) sees no internal member.
The key is public (the assemblies are public-signed): it ends a grant that a name alone satisfies, and it is no boundary
against code that sets that key on purpose, as no check in a process is against code that uses reflection. The
`Parameters` of a compiled `Statement` are a read-only copy: a cast to a list does not let a caller add, remove or
replace a parameter after the stamp. Only the list is read-only: a value that is a mutable object (an array or a list)
stays mutable through the caller's own reference to it.

A context or unit built over a provider you wrote runs the `Node` form (the context's own provider writes the text, as
it does for every statement of that context) and refuses the `Statement` form: `a Statement runs only on a provider of
the library`. A wrapper or decorator over a library provider is such a provider too (it cannot return the dialect of the
one it wraps): it compiles no runnable `Statement`, not even through `Query<T>.Compile*`, and its context runs the `Node`
form only.

**Size limits.** `StatementCompiler.Compile`, `StatementCompiler.RequiredBy` and the `Node` form of the six members refuse
a tree that is more than 1000 levels deep or has more than 1 000 000 nodes, with an `ArgumentException` that names the
limit (`ParamName` is `tree` for the two compiler members and `statement` for the run members). The check does not
recurse and comes before every other read of the tree, so a deeply nested tree built from a request (a parsed filter,
say) is an error you can catch, not a stack overflow that ends the process. The two figures are fixed.

- Depth is the number of nodes on the longest path from the root to a leaf, the root included.
- The node count counts the root once and every other node each time it is written. A node shared by two parents counts
  under both, so `And(n, n)` nested 20 times is refused. A child that a provider writes several times counts that many
  times, and so does everything under it: the operand of a `Comparable` in number or boolean order twice; the document
  and the key of a `JsonArrayContainsString` or a `MovedNumberOrEpochMillis` twice, of a `JsonArrayContainsAny` once more
  than it has values; the document of a `CustomFieldRead` four times for an instant and twice for text, number and
  boolean; the columns of a `SqliteCopyRows` twice. One figure serves both providers.
- Two kinds of repetition are not counted again, because nesting cannot multiply them: a `Param` that a history node
  writes once for each column, and the fixed copies the PostgreSQL provider makes of the parts of a migration step.
- The methods of `Query<T>` that compile or run go through `Compile`, so they refuse with `ParamName` `tree`. One
  predicate of about a thousand `&&` or `||` terms, or a long chain of `Having` calls, is a deep tree; separate `Where`
  calls are flat, except where the filters are folded into one chain (a hierarchy read, the `ON` of a join). A typed
  joined read has an earlier limit of its own: a predicate nested more than 128 levels is a `JoinReadException`
  (`JoinError.LimitExceeded`).
  `InsertData` and `CompileInsertMany` build one statement, whose rows and values all count; `InsertManyAsync` splits its
  rows by the bind-parameter limit.
- The check reads a tree through `Children()`. A node of your own given to `Compile` or `RequiredBy` must return every
  child it writes, the same on each call.
- The check does not look under a library node that holds a null where a `NodeList` is required, nor, in the `Node` form,
  under a node of your own. What stands there is not measured, so a tree that is over a limit only there ends in a
  different refusal or error, not the one that names the limit.
- Only these entry points check. A serializer you call yourself (`ISerializer.Serialize` or `Fragment`), the record
  members of a node (`Equals`, `GetHashCode`, `ToString`) and what reads a tree before it is compiled are not bounded.

A database has its own limits, and a tree within these two can still be more than it takes: the engine's error then
stands. SQLite 3.53.3 ran a left-leaning `And` chain and a chain of `Not` of depth 1000. It refuses other shapes lower,
and how low depends on the position that holds the nesting. The deepest trees that ran, measured through `ScalarAsync`:

| Nesting through | Deepest depth that ran on SQLite 3.53.3 |
|---|---|
| the right side of `And` or `Or`; a chain of `lower` calls | 834 |
| the first argument of `coalesce`; the condition of a `CaseWhen` | 833 to 834 |
| the `Otherwise` of a `CaseWhen` | 626 |
| the fallback of `coalesce` | 502 |
| the result of a `CaseWhen` | 501 |

SQLite also refused subqueries nested more than 43 deep (`Expression tree is too large`). PostgreSQL 19.0 ran each of
those shapes at depth 1000.

**Order of the refusals.** All of them are thrown by the call, before a connection or a command exists, as an
`ArgumentException` (`ParamName` is `statement`) that names the node or the cause, and `ArgumentNullException` for a null.
In order: a null argument; a disposed unit (`ObjectDisposedException`) and a committed unit (`InvalidOperationException`);
the size limits above (for a `Node`); the root; the tree (a foreign node, a node that is not a data node, a name that is
not plain or is reserved, a node in `Select.Joins` that is not a join, text, a null); that the statement is a write, for
`ExecuteAsync` (so a tree that reads and also holds one of those is refused for that, not for reading); a write or a lock
on a context from `ForReads()` (`InvalidOperationException`); and, for a `Node` only, the
capabilities the provider lacks (`CapabilityNotSupportedException`, for example `RowLock` with `LockWait.NoWait` on
SQLite). A tree that holds verbatim text and a missing capability is refused for the text. The capability check runs at
run time: the analyzer rule ORMLITE016 cannot see these calls, and a `Statement` is not checked again because compiling
it already did.

**Context and unit.** On a context the statement runs on a connection of its own, under the current `DbLane`, with the
diagnostics events, the redaction of parameters and the `ConstraintViolationException` translation of every other
statement of the library; on SQLite a write also takes the writer gate. A context from `ForReads()` runs a read on the
replica and refuses a write. In a unit it runs on the unit's connection and transaction, opens no other, and is undone
when the unit is disposed without a commit.

**What a typed statement does not do.** It runs as it is written, and a value written as a string literal (`StringLit`)
is part of the text, so it appears unredacted in the diagnostics event: pass a value as a `Param`, whose value is redacted
when it is labelled secret. It adds no soft-delete filter, no variant filter, no
tenant predicate, no entity subscriber and no hook: the caller writes the predicate (that is the point for a purge, an
erasure or a retention job). A statement compiled by a `Query<T>` carries what that query added. A node with more values
than the provider's bind-parameter limit fails in the driver; only `InsertManyAsync` splits its rows.

**Cancellation.** The token reaches the command. A token that is already cancelled raises `OperationCanceledException`
and runs nothing. How a driver stops a statement that is running differs: Npgsql cancels it on the server and aborts the
transaction of a unit, Microsoft.Data.Sqlite honours the token only before the command starts. A cancelled token is also looked at before each read and again as soon as a read completes, so
a call cancelled while a read completes never maps that row (and a read that reports the end of the rows raises instead of returning the list), and a call cancelled while rows are being mapped stops at the next row. Roll back a unit that saw a cancelled statement: on
PostgreSQL the server has aborted the transaction (as it does for any statement of the unit that fails, whichever way the
statement was run), every later statement fails with 25P02, and `CommitAsync` throws `TransactionAbortedException`
(the driver's 25P02 is its `InnerException`) instead of reporting a commit that kept nothing. Nothing is committed, the unit
stays disposable and its disposal rolls it back. `CommitAsync` asks the server with one `SELECT 1` in the unit's transaction,
so a unit that undid the failed statement with `ROLLBACK TO SAVEPOINT` commits as before (only an Npgsql connection is asked: a
connection of another kind, such as a test double or a wrapper that hides the driver, is committed as before). SQLite does not abort the
transaction on a failed statement, `CommitAsync` asks it nothing and its behaviour is unchanged. Microsoft.Data.Sqlite does not
stop a statement that is running, and the call does not return before the statement does.

## Read a table by name

A host that learns a table's name only at run time (a data-subject export, a support tool) reads every column of that
table's rows with two members on `OrmContext` and on `UnitOfWork`, with no entity class, no SQL text and no driver command:

```csharp
Task<TableReadResult> ReadTableAsync(string table, TableReadOptions? options = null, CancellationToken ct = default)
QueryStream<TableRow> StreamTableAsync(string table, TableReadOptions? options = null, CancellationToken ct = default)
```

```csharp
var read = await db.ReadTableAsync("orders", new TableReadOptions
{
    Where = ColumnPredicate.Equal(ColumnValue.Column("customer"), ColumnValue.Text("c-17")),
    OrderBy = [new TableOrder("placed_at", Descending: true), new TableOrder("id")],
    Limit = 100,
});
foreach (var column in read.Schema.Columns) Console.WriteLine($"{column.Name} {column.NativeType} {column.Kind}");
foreach (var row in read.Rows) Console.WriteLine(row["id"]);   // or row[0]; row.Pairs gives name and value in column order
```

**The row.** A `TableRow` holds one value for each column of its `TableSchema`, in the order of the database's catalogue,
and answers by position and by name (the name is compared the way the provider compares it: ASCII case-insensitively on
SQLite, exactly on PostgreSQL). A stored NULL is `null`; every other value has the CLR type of its column's `Kind`, from the
[value map of the provider](providers.md#reading-a-table-by-name-the-value-map): an exact `decimal`, a `Jsonb` document, a
`Guid`, a UTC `DateTime` and so on. `TableColumnInfo` carries the name as the catalogue spells it, the native type text,
whether the column is nullable and its `Kind`. A `byte[]` value is the row's own buffer: copy it before changing it.
`TableRow.ToString()` names the table and the number of fields and never prints a value, and no exception of this feature
carries a stored value, only table and column names, so a row or an exception that reaches a log leaks nothing.

**The options.** `Where` is a `ColumnPredicate` (see [Migrations](migrations.md)), `OrderBy` a list of `TableOrder` (a column
and a direction, in the order given), `Limit` a number of rows (0 reads none) and `Offset` the rows to skip. A NULL sorts last
on both providers. Without `OrderBy` the rows come in the engine's own order, which is not stable: a page or an export that
must be repeatable gives an order (the key columns are the natural one; the library adds none). The values of the predicate
are typed literals of the statement text, so they appear in the `StatementEvent.Text` of a [diagnostics](diagnostics.md) sink
(parameters are redacted, text is not): a host that puts personal data, such as a data-subject id, in the predicate must know
that its sink sees it.

**What is refused, and when.** The table name is one unqualified name (a schema separator is refused; the connection's own
schema search order decides which table of that name is read). Before any connection or command the call refuses, as an
argument, a null name, an empty or blank one, one holding a NUL or half of a surrogate pair, one with a dot, one over the
provider's identifier limit (63 bytes on PostgreSQL), a `sqlite_` name on SQLite (an object of the engine), a negative `Limit`
or `Offset`, an `OrderBy` term with no column, and a predicate that names a column through a source alias; the library's own
tables (the migration history and, on SQLite, the object-marker table) are a `LibraryOwnedObjectException`,
as for a migration, and a provider written outside the library, which has no table-read port, a `NotSupportedException`
naming it. Then, on the one connection that does the whole read, the catalogue decides, and the data statement runs only
when it agrees: a name that is not a table (absent, a view, a materialized view) is a `TableReadException` with
`UnknownTable`, a column the predicate or the order names that the table does not have is `UnknownColumn` naming it, and a
column whose native type the value map does not hold is `UnsupportedColumnType` naming it (every column of the table is read,
so one such column refuses the whole table, whatever the options name). A stored value the column's kind cannot hold (an
exact decimal outside the CLR range or not a number, a SQLite boolean that is neither 0 nor 1, a SQLite value that is not
stored as its column's declared kind, such as text in an `integer` column) is `UnreadableValue` for that column. Nothing is
rounded, converted or skipped.

**One lease.** One call, or one enumeration of a stream, uses one connection for the catalogue reads and the rows, so a
database gate or admission is taken once. On a context the connection is leased for the call and returned on every ending;
on a unit of work the read runs on the unit's own connection and transaction, sees its uncommitted rows and takes no lease.
A context from `ForReads()` reads the replica. The buffered form checks the token before each row.

**What it does not do.** The read is the table as stored. No soft-delete filter, variant filter, tenant predicate, visibility
rule, mask or redaction of an entity registered for that table applies, so the host owns which tables it reads and which of
their rows it may show. There is no cap on the buffered list and no limit on the size of one value: give a `Limit` or use
`StreamTableAsync` for a table that may be large (a stream reads one row at a time; a single value is still held whole in
memory). It reads tables only, one table, every column: no views, schema-qualified names, column subsets, joins or aggregates.

**Known limits on SQLite.** The catalogue is read from `main`, so a temporary view that shadows a table of `main` is read as that name. A decimal
text written by hand with more than 28 fractional digits is rounded by `decimal.Parse` instead of being `UnreadableValue` (the library never writes
one). A column is read as JSON when its stored definition names `json_valid`, so a permissive `CHECK` that also admits other text reads such a
text as a `Jsonb` that holds it. Existence and kind are planned from two reads of the schema, so a call reads it twice.
