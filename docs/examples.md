# Examples

[Documentation](README.md)

## Run the complete demo

Follow [the demo setup](../demo/README.md#run-it) to run on SQLite or PostgreSQL. The final line is `demo ok`.
The demo README lists each chapter and its source file.

## Find an example by task

| Task | Example |
| --- | --- |
| Create a database and query your first entity | [SQLite quickstart](quickstart.md) |
| Use PostgreSQL connection settings | [Switch to PostgreSQL](configuration.md#switch-to-postgresql) |
| Page reads or select keys for a batched update or delete | [Paging and ordering](queries.md#paging-and-ordering-which-terminals-take-them) |
| Load related entities or add foreign keys | [Relations sample](relations.md) |
| Save a root and explicitly permitted related rows atomically | [GraphSave cases and JIT/NativeAOT commands](../demo/GraphSave/README.md), [entry point](../demo/GraphSave/GraphSaveDemo.cs) |
| Seed a row with a reversible migration | [Write and apply a migration](migrations.md#write-and-apply-a-migration) |
| Use a unit of work, group results, or query JSON | [Demo chapters](../demo/README.md#what-each-chapter-proves) |
| Delete a row to the trash and see a restore refused by name | [Soft delete, restore, and history](../demo/README.md#soft-delete-restore-and-history) |
| Record slow statements | [Diagnostics sink example](../demo/SlowQueryReport.cs) |
