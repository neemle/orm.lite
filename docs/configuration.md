# Configure the connection

[Documentation](README.md)

## Connection options

| Option | Applies to | Purpose |
| --- | --- | --- |
| `Provider` | Both | Required. Use `sqlite` or `postgres`. |
| `Path` | SQLite | Database file path. |
| `Host`, `Port`, `Database`, `Username`, `Password` | PostgreSQL | Server address, database, and credentials. |
| `ConnectionString` | Both | Provider-specific connection settings. |
| `Url` | Both | The connection as one URL, in place of `ConnectionString` and the discrete options. [Connection URLs](#connection-urls). |
| `Pooling` | Both | Enable or disable connection pooling. |
| `MaxPoolSize`, `MinPoolSize` | PostgreSQL | Largest and smallest number of pooled connections. [Pool and timeout options](#pool-and-timeout-options). SQLite refuses both. |
| `ApplicationName` | PostgreSQL | The name the server shows for the connections (`application_name`). SQLite refuses it. |
| `CommandTimeoutSeconds` | Both | How long a statement may run (PostgreSQL), or how long SQLite waits on a busy database. |
| `BusyTimeoutSeconds` | SQLite | How long to wait for a busy database. Default: 30 seconds. |
| `ReplicaConnectionString` | PostgreSQL | A read replica for `context.ForReads()`. In code, `ReplicaDataSource` takes a data source you keep owning instead. SQLite refuses both. |
| `Diagnostics` | Both | [Statement and transaction reporting](diagnostics.md). |

## Settings sources

The provider and its credentials are configuration, not code, and reading them needs no extra package. One call,
`OrmLiteOptions.Load()`, reads the `OrmLite` block of `appsettings.json` (next to the program, else in the current
folder, and optional) and then lets `OrmLite__*` environment variables override it setting by setting (the demo does
exactly that):

```json
{ "OrmLite": { "Provider": "sqlite", "Path": "notes.db" } }
```

Open the database in C#:

```csharp
await using var db = await OrmLite.OpenAsync(OrmLiteOptions.Load());
```

The same settings come from other places through dependency-free members of `OrmLiteOptions`:
`FromEnvironment()` (only the environment), `FromJsonFile(path, section, optional)` (a settings file other than
`appsettings.json`), `FromConnectionString("postgres", "Host=...;Database=...")`, and `FromSettings(pairs)`, the
binder the others use, which takes any sequence of `key, value` pairs whose keys read `OrmLite:Host` or `OrmLite__Host`.
An application that already has an `IConfiguration` passes it as is, and the core package gains no dependency:

```csharp
var options = OrmLiteOptions.FromSettings(configuration.AsEnumerable());
```

A key of the block that is not a setting, a port that is not a number and a missing provider are start-up errors that
name what is wrong; nothing is ignored silently.

## Switch to PostgreSQL

Add the PostgreSQL package from the [local feed](installation.md). Then set the provider and connection options in
`appsettings.json`. The same application code opens the new provider when it calls `OrmLiteOptions.Load()`:

```bash
dotnet add package Neemle.OrmLite.Postgres --version 0.1.0
```

Set the PostgreSQL connection in `appsettings.json`:

```json
{ "OrmLite": { "Provider": "postgres", "Host": "localhost", "Port": 5432, "Username": "postgres", "Database": "mydb" } }
```

`Provider` names the database and has no default: leaving it out is a start-up error that lists the installed
providers, and naming one whose package is not referenced is a start-up error that names the package to add.
`ConnectionString` is accepted by both providers for settings the discrete fields do not cover; fields a provider
does not use (`Path` for PostgreSQL, `Host` for SQLite) are refused by name, not ignored.

## Pool and timeout options

`MaxPoolSize`, `MinPoolSize`, `ApplicationName` and `CommandTimeoutSeconds` are typed settings of `OrmLiteOptions`. They
bind like every other key (`OrmLite:MaxPoolSize`, `OrmLite__MaxPoolSize`, the JSON file, `FromSettings`), and a value
that is not a whole number is a start-up error that names the key. Each one is applied to the data source the provider
creates, so two `OrmLiteOptions` with different sizes give contexts with independent pools of those sizes. A context
opens one data source, and so one pool, for each of its three lanes (request, background and operations); the size
is that of each pool.

```json
{ "OrmLite": { "Provider": "postgres", "Host": "db", "MaxPoolSize": 20, "MinPoolSize": 2,
               "ApplicationName": "billing-api", "CommandTimeoutSeconds": 60 } }
```

| Option | PostgreSQL | SQLite |
| --- | --- | --- |
| `MaxPoolSize` | `Maximum Pool Size`; at least 1 | Refused by name |
| `MinPoolSize` | `Minimum Pool Size`; at least 0 and not above the maximum | Refused by name |
| `ApplicationName` | `Application Name`; not blank | Refused by name |
| `CommandTimeoutSeconds` | `Command Timeout`; at least 0 (0 means no limit) | The `Default Timeout` of the connection, which is also the wait for a busy database; at least 1 |

Nothing is ignored and nothing wins silently. Each of these is refused by name when the data source is created, before
any connection opens:

- A value the connection string already carries. `MaxPoolSize` beside `Maximum Pool Size=` (or `Max Pool Size=`) in
  `ConnectionString` is an error, as are the other three beside their keywords; set each in one place. A typed
  `MinPoolSize` with a `Maximum Pool Size` in the connection string is fine, and the pair is then checked together.
- `MaxPoolSize` below 1, `MinPoolSize` below 0, `MinPoolSize` above the maximum, `CommandTimeoutSeconds` below 0 and a
  blank `ApplicationName`.
- `MaxPoolSize` or `MinPoolSize` while pooling is off (`Pooling` false, in the option or in the connection string),
  because there is no pool to size.
- On SQLite, `MaxPoolSize`, `MinPoolSize` and `ApplicationName`, which it has no meaning for, as `Host` is refused there.
- On SQLite, `CommandTimeoutSeconds` below 1 (0 waits forever on a busy database), beside `BusyTimeoutSeconds` (one
  driver setting, so only one of the two), and beside a `Default Timeout` or `Command Timeout` in the connection string.

## Admission queue

Before the library opens a connection it takes a place in a queue, and it opens one only when the pool has a connection
to spare. The queue is on by default and has no switch. It never rejects a caller, has no length limit, no timeout and
no priority, and serves callers in the order they arrived; the only way out of it is the caller's own cancellation
(`OperationCanceledException`). A caller that finds the pool full waits, with no connection held, and goes on when an
earlier lease ends.

[Demo chapter 17u](../demo/AdmissionQueueDemo.cs) shows the admission queue on SQLite and PostgreSQL.

Two settings give a limit per lane, the number of connections of that lane's pool the library holds at once:

```json
{ "OrmLite": { "Admission": { "Request": { "MaxActive": 20 }, "Background": { "MaxActive": 4 } } } }
```

They bind like every other key: `OrmLite:Admission:Request:MaxActive` and `OrmLite:Admission:Background:MaxActive` (the
environment spelling is `OrmLite__Admission__Request__MaxActive`), the JSON file, `FromSettings` and code
(`options.Admission.Request.MaxActive = 20`). A value that is not a whole number is a start-up error that names the key,
and so is a value below 1: `OrmLite.OpenAsync` throws `ArgumentOutOfRangeException` named by the full key before the
provider or any pool is created. There is no setting for a queue length, a queue timeout or an Ops-lane limit, and an
`Admission` key that names none of the two limits is refused by name.

A limit that is not set keeps the default of the provider, which is stated for the pool, not for the lane:

| Provider | Default limit | Shared by |
| --- | --- | --- |
| SQLite | 1 connection per database | the Request and Background lanes and every context of that database in the process |
| PostgreSQL | the pool's `Maximum Pool Size` (the driver's 100 when the connection string names none); none when `Pooling` is off | each pool: the Request lane and the Background lane are two pools with a limit each |
| Another provider | none, unless its factory states one | |

A limit you set replaces the default for that lane only, and it is private to that lane of that context (a context with
its own setting does not share it with another). On PostgreSQL the default is the size of the driver's pool, so
the driver's own wait at a full pool never runs for a source of this library and the error it raised after the
connection `Timeout` (pool exhausted) is gone: the caller waits in order instead. The driver's pool still does its own
work (it reuses connections, prunes idle ones, and a connection that fails to open fails as before), and a limit you set
above the pool's `Maximum Pool Size` brings the driver's wait and its pool-exhausted error back.

What takes a place, and for how long:

- Every connection the library leases takes one: a query, a command, a unit of work, a stream, a graph save, a schema
  read. A unit of work or a stream keeps its place from the moment it opens its connection until it ends, so another
  caller's read waits behind it. A place is returned when the connection is closed or disposed, once, whatever way the
  lease ends (success, a provider error, a failed open, a cancellation, a broken connection).
- The Ops lane, the maintenance calls and the connection of an exclusive maintenance scope are never queued, so
  maintenance is not stuck behind a full queue.
- The order is the gate of an exclusive scope first (see [Exclusive access](maintenance.md#exclusive-access)), then the
  queue, then the open: a caller held at a raised gate takes no place in the queue until the gate is lowered.
- The read replica of `OrmContext.ForReads()` is one pool for all three of its lanes, so it has one limit, the pool's
  default; the lane settings above size the primary's lanes and are not applied to it. Two contexts built from one
  `OrmLiteOptions.ReplicaDataSource` share that one limit.

### What the queue does not do

- **A second lease in one flow waits.** A flow that holds a lease and asks for another at the limit (on SQLite, where the
  default is one connection, a stream or a `UnitOfWork` plus another query on the same context outside it) waits until
  its token is cancelled. Nothing detects it. The symptom: the second call neither returns nor throws, a flow that
  passes no cancellation token never comes back, and one that passes a token ends with `OperationCanceledException` when
  the token fires, while the first lease sits idle and the database is not busy. Before the queue the same code ended
  with a SQLite busy error naming the single-writer gate (a second `UnitOfWork`, or a write outside the one that is open)
  or ran on a second connection (a read beside a stream). Two remedies. Restructure: do the work inside the unit of
  work or the stream on the connection you already hold (`UnitOfWork.Connection`, `Query.On(work)`), or end the first
  lease before the second call. Or, when the second connection is meant (a read beside a stream of a database that can
  serve one), give the lane an explicit limit above one (`OrmLite:Admission:Request:MaxActive`); a second writer still
  waits for the writer gate behind the first.
- **A connection that is never closed keeps its place.** There is no lease timeout. A leaked connection shrinks the
  pool by one for as long as the process lives, and on the SQLite default it stalls that database for every lane and
  context until the process ends. Dispose what you open, and pass a `Timeout` to every `AcquireExclusiveAsync`.
- **A caller that stops waiting without cancelling stays queued.** Only the caller's token takes a waiter out of the
  queue. A host that gives up on an open without cancelling it (a `Task.WhenAny` against a delay, a call nobody awaits)
  leaves its waiter in place: when a place comes back it is handed to that waiter, which opens a connection nobody
  receives, and that connection keeps the place until it is disposed, as in the leaked connection above. Cancel the token
  you gave the call when you stop waiting for it.
- **There is no fail-fast and no observability.** Overload used to show as the driver's pool-exhausted error; it now
  shows as growing latency and memory. The library exposes no queue depth or wait time and logs none. A waiter costs a
  list node, a task completion source, a cancellation registration when its token can fire, a gate ticket, the
  not-yet-opened connection object and the captured context of the waiting flow; no per-waiter size is measured or
  promised. The host must bound its own concurrency upstream and pass every call a token tied to the request (a web
  host passes `HttpContext.RequestAborted`), because a token that never fires is no way out.
- **No fairness beyond arrival order.** A long lease delays everyone behind it. On SQLite the Request and Background
  lanes share one place, so a background job that holds it delays requests; there is no per-lane or per-tenant share.
- **A writer is let past the queue.** The flow that holds the SQLite writer gate is admitted without waiting for a place,
  and so is every lease taken by the tasks that flow forks while it holds the gate. Without that, a writer that holds
  the gate and waits for a place and a unit of work that holds the only place and waits for the gate would wait for each
  other. The number of leases can therefore exceed the limit by the writer holder's own lease parallelism: one lease for
  a flow that takes one, N for a flow that forks N. Every other caller stays within the limit and waits behind them.
- **A `GatedDataSource` you build by hand is not limited.** Only `OrmLite.OpenAsync` gives a data source the plan that
  says each lane's limit; one built with the public constructor has no plan and queues nobody.
- **The limit counts this library's leases only.** Application code or another library that uses the same
  `DbDataSource` (a replica you pass in, for one) escapes it, so leave `Maximum Pool Size` headroom for them. A provider
  that reports no database key gives one limit per context, not per source. A limit you set per lane is private to that
  lane of that context: two contexts with their own settings do not share it.
- **A second name for one SQLite file shares the place of the first name seen, where the host can tell.** Like the
  database gate, the place is keyed by the file the engine opens, and a hard link to a file takes the key of the first
  name seen for it: verified in CI on Linux, implemented from the platform documentation and not exercised in CI on
  Windows and macOS. Linux needs glibc 2.28 or later and a kernel 4.11 or later. On musl (Alpine) and Bionic, on BSD, on
  an older glibc or kernel, on a big-endian CPU and on any other host a hard link is a different key and has a place of
  its own (see [SQLite concurrency](providers.md#sqlite-concurrency)).

## Connection URLs

`Url` gives the whole connection in one setting, in place of `ConnectionString` or `Host`, `Port`, `Database`,
`Username`, `Password` and `Path`. It binds like every other key (`OrmLite:Url`, `OrmLite__Url`, the JSON file) and
`Provider` still says which database it is for:

```json
{ "OrmLite": { "Provider": "postgres", "Url": "postgres://app:s%40fe@db.example:5432/orders?sslmode=require&schema=billing" } }
{ "OrmLite": { "Provider": "sqlite", "Url": "sqlite:///var/data/notes.db?mode=rwc&cache=shared" } }
```

A URL beside `ConnectionString` or any of the discrete options is refused naming both, so there is one place to say
where the database is. Typed options that are not part of the connection (`Pooling`, `BusyTimeoutSeconds`, the
[pool and timeout options](#pool-and-timeout-options)) still apply, and one the URL also carries is refused by the
typed option's name, as it is beside a `ConnectionString`.

**PostgreSQL** reads `postgres://` and `postgresql://` URLs: `user:password@` (percent-decoded; a `@`, `:`, `/`, `?`,
`#` or `%` in either is written `%40`, `%3A`, `%2F`, `%3F`, `%23`, `%25`), `host` (an IPv6 address in brackets),
`:port` and `/database`. An `@` in a query value is written `%40` too: a query that holds a literal `@` is refused
before any of it is read, and so is a raw `@` in the database name, which is written `%40` (a password with a `/` in it
otherwise reads as a host and a database). The query options are all mapped, and any other is refused by name:

| Query option | Becomes | Values |
| --- | --- | --- |
| `sslmode` | `SSL Mode` | `disable`, `allow`, `prefer`, `require`, `verify-ca`, `verify-full` |
| `schema` | `Search Path` | the schema name |
| `application_name` | `Application Name` | any name |
| `max_pool_size`, `min_pool_size` | `Maximum Pool Size`, `Minimum Pool Size` | whole numbers, at least 1 and at least 0 |
| `command_timeout` | `Command Timeout` | whole seconds, at least 0 |

**SQLite** reads `sqlite:` URLs: `sqlite:notes.db` (relative to the working directory), `sqlite:///var/data/notes.db`
and `sqlite:///C:/data/notes.db` (a drive), percent-decoded. The absolute form is normalised by URI rules: `.` and `..`
segments are resolved before the file opens (`sqlite:///a/../b.db` opens `/b.db`); the relative form keeps the path as
given. A URL with a host is refused. The query options are
`mode` (`ro`, `rw`, `rwc`, `memory`; the default is `rwc`) and `cache` (`shared`, `private`, `default`).

Refused, each naming `OrmLite:Url` and, for a query option, its key: a URL the provider cannot read (another scheme, a
fragment, a database name with a slash, a port that is not a number), a query option that is not mapped, an empty
one, one without a value, one given twice, one whose value is not valid, a query that holds an `@` and a query option whose
name is not a plain name (1 to 64 letters, digits, `_`, `.` or `-`; it is refused without being repeated). A message
never repeats the URL, the user, the password or a value that was not understood, and repeats a query option's name
only when it is a plain name, so a password in a URL does not reach a log through an error, even when an unescaped `?`
in it makes the rest read as the query.

For compile-time options, see [Build properties](build-properties.md).
