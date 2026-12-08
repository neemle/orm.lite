# SQL diagnostics

[Documentation](README.md)

## Report slow statements

Assign a diagnostics sink before opening the connection. This example sets a 200 ms threshold.

```csharp
options.Diagnostics.Sink = mySink;
options.Diagnostics.SlowThreshold = TimeSpan.FromMilliseconds(200);
```

See [diagnostics in the demo](../demo/README.md) and its [sink source](../demo/SlowQueryReport.cs) for a complete example.

## What the sink receives

`OrmLiteOptions.Diagnostics` routes the SQL the provider serialised, its elapsed time, rows affected, connection and
transaction ids, and the transaction begin, commit and rollback events to a sink you assign: every statement, only
those over a threshold, or a sample.

A statement run by [`OrmContext.Maintenance`](maintenance.md) arrives with `Kind = StatementKind.Maintenance` and
`Operation` set to the `MaintenanceOperation` it ran for (for example `MaintenanceOperation.Checkpoint`); `Operation`
is null on every other statement. The operations are `Checkpoint`, `Vacuum`, `Analyze`, `Reindex`, `IntegrityCheck`
and `Exclusive`: the enter and exit commands of an [exclusive scope](maintenance.md#exclusive-access) on PostgreSQL, one
event each (SQLite sends none). The OpenTelemetry activity carries the operation's name in the `orm.operation` tag.

A maintenance statement is one event for the whole command: its `Elapsed`, its `Error` and its activity cover executing
the command, the provider's reading of the answer and disposing the reader, and the event is reported once, after the
reader is disposed. An exception the provider's read throws (for example `MaintenanceUnexpectedResponseException`) is
therefore the event's `Error`, the same instance the caller receives, and a statement with an `Error` is reported at
`Error` level even when `StatementLevel` is `None`, as a failure of the command itself already is. That holds while
diagnostics report anything at all: a slow threshold with a `SlowLevel`, or a `TransactionLevel`, is set. With every level
`None` nothing is reported, whatever the sink. If the read throws and the reader then also fails to dispose, the
read's exception is the one the caller receives and the event records; if the read succeeds and the disposal throws,
that exception is. An ordinary reader statement ends when its reader opens: the caller reads the rows afterwards, so its
`Elapsed` leaves them out.

## Parameter values and redaction

- **Default:** Parameter values are excluded. With no sink, diagnostics does not time statements or allocate events.
- **With values enabled:** Secret-looking text is replaced in full, including non-string values converted to text.
  The redactor recognises labels such as `password`, `token`, `api_key`, `api key`, `pin`, and `Authorization`
  in JSON, headers, query strings, and `a=b` pairs. It also recognises escaped JSON labels.
  A parameter whose own name is a secret label (`Param.Alias` `password`, a name such as `@api_key` or `:token`) has its
  value replaced in full whatever the value looks like, short or long, and a null value stays null.
- **Limit:** Short secrets in a parameter whose name is not a label, and that carry no label inside the value text, may
  escape detection.
