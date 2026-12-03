# Shard the rows of one table across SQLite files

[Documentation](README.md)

`OrmLite.OpenShardedAsync` spreads the rows of ONE mapped table over two or more SQLite database files with the same
schema. You declare the files and a routing key; every keyed operation goes to exactly the file its key selects, or is
refused. Nothing is sharded unless you opt in: a project that opens one file with `OrmLite.OpenAsync` is unchanged. This
is not a way to put different tables in different files, and it is not a read replica (see
[Configure the connection](configuration.md)).

The working case is [chapter 17ab of the demo](../demo/README.md#sharding-chapter-17ab): the model is
`demo/ShardOrder.cs`, the case is `demo/ShardingDemo.cs`.

## What you declare

```csharp
var layout = new ShardLayout(
    SetId: Guid.Parse("c0de1330-0000-4000-8000-00000000ab17"),   // names the set; stamped into every file
    RoutingVersion: 1,                                           // 1 or more; stamped into every file
    ApprovedDirectory: "/var/lib/orders",                        // the one private directory that holds every file
    Slots: [new ShardSlot(0, new OrmLiteOptions { Provider = "sqlite", Path = "/var/lib/orders/orders-0.db" }),
            new ShardSlot(1, new OrmLiteOptions { Provider = "sqlite", Path = "/var/lib/orders/orders-1.db" })]);

var binding = ShardBinding<ShardOrder>.Create(ShardOrderOrm.Descriptor, ShardOrderOrm.Map, ShardOrderOrm.Values,
    new ShardKeys<ShardOrder>(nameof(ShardOrder.Customer), o => o.Customer, nameof(ShardOrder.Id), o => o.Id));

await using var orders = await OrmLite.OpenShardedAsync(layout, binding);
await orders.MigrateAsync(binding.Baseline("v1"));        // creates, stamps and migrates every file
await orders.InsertAsync(order);
var row = await orders.GetAsync(order.Customer, order.Id);
```

- **Routing rule.** The routing key is one non-null `long` property of the entity; the primary key is one non-null,
  caller-assigned `Guid`. A row goes to slot `key % N`, normalised to be never negative (`-1` with two slots is slot 1;
  `long.MinValue` with three slots is slot 1). `ShardRouting.SlotOf(key, count)` is that rule and reads nothing else, so
  a key lands in the same slot in every process, after a reopen, on JIT and NativeAOT and on .NET 10 and 11. The order
  of the `Slots` list never changes it.
  Host values that are not `long` (a customer name, a date) map to a `long` in your code.
- **Slots are fixed.** Indexes run `0..N-1` without a gap, `N >= 2`, and one slot is one file for the life of the
  routing version. There is no rebalancing: changing `N`, the files or the version is a different layout, and a file
  stamped for another layout is refused (below).
- **Map the entity with `Managed = false`.** A `[Table]` entity is Managed by default, and the generated baseline of
  `db.MigrateAsync()` would also create it in your ordinary single database. `[Table("shard_orders", Managed = false)]` leaves
  the table to the sharded migration alone (`ShardOrder` in the demo).
- **A copy.** The layout is copied when the table opens. Changing your `ShardLayout`, its slot list or the
  `OrmLiteOptions` afterwards changes nothing that is open. Only `Provider` and `Path` of each slot's options are read
  (the location); any other option that is set (a pool size, a timeout, a diagnostics sink, a replica, a host, a
  password) is refused by name, never by value.

## The four operations, and what is not offered

| Operation | Result | Where it runs |
| --- | --- | --- |
| `InsertAsync(row)` | none; the row's own keys are bound | the file of `row`'s routing key |
| `GetAsync(shardKey, id)` | the row or `null` | the one file of `shardKey` |
| `UpdateAsync(shardKey, id, replacement)` | rows changed, 0 or 1 | the one file of `shardKey`; every non-key column is replaced; the replacement must carry the same two keys |
| `DeleteAsync(shardKey, id)` | rows removed, 0 or 1 | the one file of `shardKey` |

Every read, update and delete binds BOTH keys, so the same `Guid` in two files is two different rows, and a wrong routing
key that falls in the same file finds, changes and removes nothing. An ordinary primary key is not made unique across
files; that is your choice to make. A read opens a unit of work, so it takes that one file's write lock for its short
duration (the same single-writer rule as every SQLite operation of the library).

There is NO query, no keyless read or write, no ordering, paging, count or other aggregate over several files, no join, no
graph, no streaming, no upsert, no bulk insert, no change of a row's routing key, no move of a row between files, no write
to several files and no transaction across files, no caller-supplied connection, transaction or data source: the type
has no such member, so an unsafe call does not compile, and nothing returns a subset of the files as if it were the whole.
A row is changed in one file only. Several files never commit together: a failure after one file changed leaves that file
changed, and the migration report says which.

A descriptor the point operations cannot honour is refused when you bind it (`UnsupportedMapping`): a view, soft delete,
a row version, a generated key, a composite key, a single-table family, a calculated or JSON column, a foreign key or
relation, a relation-loading policy, or a table with nothing but the two keys. Your ordinary mappings keep working on
an ordinary context.

## Files: which are admitted

Before any SQLite call for any file, the SQLite provider checks, from file metadata alone (the Linux `statx` call, which
does not follow a link, and the process mount table), that:

1. the host is a 64-bit little-endian Linux process on glibc whose architecture is one the provider admits (see
   [the admitted profile](#the-admitted-profile)), and the approved directory is on a local `ext4` mount;
2. the approved directory is absolute and normalised and every component is a real directory (no link);
3. every slot is a plain file name directly inside it, not a sidecar name (`-wal`, `-shm`, `-journal`) and not another
   slot's name plus a sidecar suffix;
4. every existing database file and sidecar is a regular file with one link on the same mount, and no two slots are the
   same device and inode (a hard-link alias is refused).

A path in a connection string or URL is not admitted: the location is `Path`. The directory is yours: the library
assumes no other principal renames, relinks or edits the files while a table is open (a principal with write access to
the directory can defeat any path check). Each operation checks the path against the identity admitted for it again just
before it opens the file, and then reads the file's stamp on that connection (below), so a replaced, removed or foreign
file is refused rather than read.

Any other host is refused with `ShardingRefusalKind.UnsupportedProfile` BEFORE any file is looked at, with no file created,
and the message names no architecture. Ordinary single-file SQLite is not affected on any host.

### The admitted profile

The admitted architecture and filesystem set is one constant in the SQLite provider
(`SqliteShardProfile.AdmittedArchitectures`, with `ext4` as the filesystem). It admits Linux arm64 and Linux x64 (both
64-bit, little-endian, glibc, local ext4). macOS, Windows, musl, 32-bit and big-endian hosts, any other architecture, and
overlay, tmpfs and virtiofs directories are refused. The constant, not this page, is the authority; widening it to another
architecture, libc or filesystem is a separate change that needs its own recorded witness.

### The x64 receipt

x64 is admitted on one recorded witness (W-x64): the file-identity checks of `ShardProfileTests` (Integration tier) passed on
a genuine x86_64 Linux kernel, comparing the `statx` primitives with the `stat` utility (inode, link count, file type,
device, a hard-link alias, a symbolic link, a sidecar, an absent path) and the mount id with the first field of the raw
`/proc/self/mountinfo` line of the mount that holds the directory (GNU `stat` has no mount-id field). Receipt: CI run
`47153600753`, commit `5b156a7e603f51e795b771632fd025c776dcca52`, job `2 test (.NET 10.0.x)`:
`machine=x86_64 kernel=7.0.0-1018-aws process=X64 glibc=True fs=ext4 mountId=48 runner=ubuntu2620261129.15.1`. CI runs the
same positive tests natively on x64 JIT, and fails (never quietly takes the refusal path) when a host the constant admits has
a scratch that is not ext4. What is NOT claimed: a NativeAOT x64 run of the sharded case or of the `statx` binding against
files (the NativeAOT proof is on arm64), and an x64 process under emulation (it is neither claimed nor detected; it rests on
the same checks that refuse what the kernel does not report). The `ALL8` matrix of the demo case is receipted on arm64.

## Migrations, reopen and failure truth

`ShardedTable<T>.MigrateAsync(plan)` is the only thing that creates a file. A `ShardMigrationPlan` is explicit and finite:
a table name and versioned contributions, each of which may only create the declared table, add a column to it or add an
index on it (`binding.Baseline("v1")` is the `CREATE TABLE` of the descriptor; `.Then("v2", nodes)` adds a version). The
generated registry is never read, so another table of the same assembly cannot ride along, and a drop, a rename, a
foreign key, an opaque SQL text or an operation on another table is refused (`InvalidMigrationPlan`) before any file is
opened. The plan must also be the plan of the table the binding maps, and a `CREATE TABLE` of that table must declare the
routing column not null and the primary key (`InvalidMigrationPlan` otherwise, before any file is opened).

Versions are applied in the order they are written: `.Then(...)` adds a version that is applied after the ones already in
the plan, whatever the version names sort like (a plan written `v1`, `v2`, `v10` applies `v10` last). This is the one
difference from the library's ordinary migration runner, which orders by version name; the sharded run hands the runner
one version at a time. A file's history is checked by membership: it must be exactly the first versions of the plan as
written, so files that hold `v1` and `v2` accept the same plan extended with `v10`.

1. The plan is validated; then every EXISTING file is read-only checked: it must carry this set's stamp for this slot,
   routing version and slot count, and its migration history must be empty or exactly the first versions of the plan. A
   file that fails (another set, an unstamped file left by an interrupted creation, a history the plan does not know)
   refuses the whole run before any file changes (`IdentityMismatch`). An interrupted creation is never adopted: delete
   the file and run again.
2. Slots are then handled in ascending order, each alone: an absent file is created exclusively (it fails if anything,
   even a link, is already there) with owner-only permissions, put in WAL mode, and stamped with a one-row
   `orm_shard_stamp` table; then the versions it lacks are applied by the library's normal migration runner, each in its
   own transaction of that one file, recorded in that file's own `schema_migrations` table.
3. The read-only check of a file can leave its `-wal` and `-shm` sidecars next to it (the last connection to a WAL file
   was read-only and cannot delete them); they are plain files in the admitted directory and are admitted as such. The
   result is a `ShardMigrationReport`: per slot, `Applied`, `AlreadyCurrent`, and whether this run created the file,
   with the versions the file holds. A rerun of the same plan reports `AlreadyCurrent` everywhere and changes nothing.
4. A failure (or a cancellation) stops the run at that slot and throws `ShardMigrationException` with the same report:
   earlier slots stay committed and say so, the failing slot is `Failed` with the versions it was seen to hold afterwards
   (its own transaction rolled back, so an earlier version may still be committed), or `Unknown` when it cannot be read,
   and later slots are `NotStarted`. The original exception, a cancellation included, is the inner exception. Nothing is
   retried and nothing is rolled back across files. Fix the cause and run the same plan again: it resumes where each file
   stands.

Run `MigrateAsync` before the table serves operations, not beside them: it records the identity of the files it creates in the
open table, and an operation that reaches a slot whose file does not exist yet is refused (`UnavailableShard`).

## Refusals

Every refusal is a `ShardingRefusedException` with a `Kind`, a `Stage` and an opaque `ShardId` (`slot-0`, `slot-1`, ...).
The message never carries a path, a directory, a key, a parameter, a connection string or a native error text.

| `Kind` | When |
| --- | --- |
| `UnsupportedProvider` | the provider has no sharding port: PostgreSQL, and any provider written before it existed; before any connection |
| `InvalidLayout` | fewer than two slots, a gap or a duplicate index, an empty set id or directory, a routing version below 1, mixed providers, or an option outside the location |
| `UnsupportedMapping` | a descriptor the point operations cannot honour |
| `UnsupportedProfile` | the host or the directory's filesystem is outside the admitted profile |
| `UnsafeLocation` | a path outside the directory, a link, a hard-link alias, a sidecar of another slot or without its file, a non-plain file |
| `IdentityMismatch` | a file replaced since it was admitted, or stamped for another set, slot, routing version or slot count, or unstamped |
| `UnavailableShard` | the slot's file does not exist (an ordinary operation never creates it), or the file's writer gate was not free within the busy timeout |
| `InvalidKey` | an empty `Guid`, or a row whose values disagree with its two key reads |
| `InvalidMigrationPlan` | a plan for another table than the bound one, without a `CREATE TABLE` that declares the routing column not null and the primary key, or with an operation that is not a create or additive change |
| `Disposed` | a call after `DisposeAsync` |

A key cannot be missing or null (it is a `long`); an out-of-domain key does not exist for a 64-bit key, and every `long` has
a slot. A call without a resolvable key does not exist (see the table of operations).

## Custody, cancellation and cleanup

Every call opens one file on its own unpooled connection, takes that file's writer gate and its own transaction, runs one
statement and commits, then gives all of it back, in order, whether the call succeeded, failed or was cancelled; the
cancellation token is passed to the gate, the open and the command, and the cleanup does not look at it. The primary
failure is the exception you see, unchanged. A release that fails after the commit is a `ShardCleanupException` whose
`Committed` is true; a release that fails after a failed call is named in the failure's `Data["orm.shard.cleanup"]`. A lock
wait on another process inside `BEGIN IMMEDIATE` is bounded by the driver busy timeout (30 s), not by the cancellation
token. A wait on the file's single-writer gate that runs out is `UnavailableShard` naming `slot-N` only; the gate's own
message names the database path and is not passed on. A call that cannot reach exactly its file refuses instead of reading
or writing another. The sharded table never takes a connection or transaction from you and never commits or disposes
anything that is yours.

## Known limits

- The directory check of a file runs when an operation acquires the slot; the read-only inspection and the creation during
  `MigrateAsync` rely on the host not changing the directory while the table is open (host custody of the directory).
- If the process cannot read `/proc/self/mountinfo` because of a permission error, the failure is that raw
  `UnauthorizedAccessException`, not a typed `UnsupportedProfile`.
- A layout directory of `/` is not refused: the slot files would live in the filesystem root. Give a dedicated directory.

## PostgreSQL

PostgreSQL has no file sharding. `OrmLite.OpenShardedAsync` with a PostgreSQL layout is refused with
`UnsupportedProvider` before any connection opens, and your ordinary PostgreSQL use is unchanged. The demo chapter runs
that refusal as an explicit control on its PostgreSQL leg.

## Run the case

The same case runs on both providers and both runtimes: `dotnet run --project demo -c Release -- shard sqlite` and
`... -- shard postgres` (JIT, and a NativeAOT publish of the same project, on .NET 10 and .NET 11); each prints the
runtime, JIT or NativeAOT, architecture and provider it ran on, and ends with `shard chapter ok`. The commands, the Docker
form with an ext4 volume and the PostgreSQL setup are in [the demo README](../demo/README.md#sharding-chapter-17ab). The real-file
tests are `Neemle.OrmLite.Tests.Integration` (`Sharding/`); set `ORMLITE_SHARD_SCRATCH` to a directory on a local ext4
volume to run them positively in a container, otherwise they assert the typed refusal on a host outside the profile. Nothing in the
case or the tests names a real path, a credential or a customer: the files are scratch files of synthetic rows.

## What is not claimed

No tenancy or isolation model, no even-load claim, no performance, no compliance statement and no cross-file
atomicity. The host's jurisdiction, regime, data classes, retention, encryption and capacity are not known to the
library and are not asserted here.
