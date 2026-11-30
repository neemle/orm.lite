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
