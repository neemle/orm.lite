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

## Parameter values and redaction

- **Default:** Parameter values are excluded. With no sink, diagnostics does not time statements or allocate events.
- **With values enabled:** Secret-looking text is replaced in full, including non-string values converted to text.
  The redactor recognises labels such as `password`, `token`, `api_key`, `api key`, `pin`, and `Authorization`
  in JSON, headers, query strings, and `a=b` pairs. It also recognises escaped JSON labels.
- **Limit:** Short, unlabelled secrets may escape detection.
