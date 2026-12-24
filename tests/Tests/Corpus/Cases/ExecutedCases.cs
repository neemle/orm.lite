using System.Data.Common;
using System.Linq.Expressions;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Corpus.Cases;

internal static class ExecutedCases
{
    private const string G = "executed";

    private sealed record Env(RecordingLog Log, RecordingScript Script, RecordingDataSource Source, OrmContext Ctx);

    private static readonly Guid Project = Guid.Parse("30000000-0000-0000-0000-000000000003");

    private static void Exec(CorpusRun run, string name, Action<RecordingScript>? script, Func<Env, Task<string>> body, int? maxBind = null) =>
        run.Rec.Text(G, name, () =>
        {
            var log = new RecordingLog();
            var rules = new RecordingScript();
            script?.Invoke(rules);
            var source = new RecordingDataSource(log, "primary", rules);
            ISqlProvider provider = maxBind is { } limit
                ? new BindLimitProvider(PostgresProvider.Instance, limit)
                : PostgresProvider.Instance;
            var ctx = new OrmContext(source, provider);
            string outcome;
            try
            {
                outcome = body(new Env(log, rules, source, ctx)).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                outcome = "threw " + ex.GetType().FullName + ": " + ex.Message;
            }
            return log.Render() + "-- outcome\n" + outcome + "\n";
        });

    private static string Show(object? value) => CorpusFormat.Value(value);

    private static string Rows(IEnumerable<object?[]> rows) => "[" + string.Join("; ", rows.Select(r => string.Join(", ", r.Select(Show)))) + "]";

    public static void Register(CorpusRun run)
    {
        var a = CorpusWorld.RowA;
        var b = CorpusWorld.RowB;
        var tenant = CorpusWorld.Tenant;
        var ids = new List<Guid> { a, b };

        Exec(run, "query-count-soft", s => s.WhenContains("count(*)", ScriptedResult.OfScalar(3L)),
            async e => Show(await e.Ctx.Query<CorpusTask>().Where(t => t.Rank > 1).CountAsync()));
        Exec(run, "query-any-is-count-greater-than-zero", s => s.WhenContains("count(*)", ScriptedResult.OfScalar(0L)),
            async e => Show(await e.Ctx.Query<CorpusNote>().AnyAsync()));
        Exec(run, "query-count-with-no-scalar-answer", null,
            async e => Show(await e.Ctx.Query<CorpusNote>().Where(n => n.Active).CountAsync()));
        Exec(run, "query-sum", s => s.WhenContains("coalesce(sum(", ScriptedResult.OfScalar(12L)),
            async e => Show(await e.Ctx.Query<CorpusNote>().Where(n => n.Active).SumAsync(n => n.Views)));
        Exec(run, "query-sum-soft", s => s.WhenContains("coalesce(sum(", ScriptedResult.OfScalar(4)),
            async e => Show(await e.Ctx.Query<CorpusTask>().SumAsync(t => t.Rank)));
        Exec(run, "query-scalar-soft", s => s.WhenContains("LIMIT 1", ScriptedResult.OfScalar(7)),
            async e => Show(await e.Ctx.Query<CorpusTask>().Where(t => t.Name == "n").ScalarAsync<int>(t => t.Rank)));
        Exec(run, "query-scalar-null-answer-is-the-default", s => s.WhenContains("LIMIT 1", ScriptedResult.OfScalar(DBNull.Value)),
            async e => Show(await e.Ctx.Query<CorpusNote>().ScalarAsync<int>(n => n.Rank)));
        Exec(run, "query-scalar-integer-answer-converts-to-int",
            s => s.WhenContains("LIMIT 1", ScriptedResult.OfScalar(7L)),
            async e => Show(await e.Ctx.Query<CorpusNote>().ScalarAsync<int>(n => n.Rank)));
        Exec(run, "query-scalar-int32-answer-widens-to-long",
            s => s.WhenContains("LIMIT 1", ScriptedResult.OfScalar(7)),
            async e => Show(await e.Ctx.Query<CorpusNote>().ScalarAsync<long>(n => n.Rank)));
        Exec(run, "query-scalar-text-answer-converts-to-guid",
            s => s.WhenContains("LIMIT 1", ScriptedResult.OfScalar("a0000000-0000-0000-0000-00000000000a")),
            async e => Show(await e.Ctx.Query<CorpusNote>().ScalarAsync<Guid>(n => n.Id)));
        Exec(run, "query-constructor-maps-the-rows-it-reads",
            s => s.WhenContains("FROM \"corpus_notes\"", ScriptedResult.OfRows([typeof(Guid), typeof(string)], [a, "first"], [b, "second"])),
            async e =>
            {
                var rows = await new Query<CorpusNote>(e.Ctx, r => new CorpusNote { Id = r.GetGuid(0), Title = r.GetString(1) }).OrderBy(n => n.Title).ToListAsync();
                var first = await new Query<CorpusNote>(e.Ctx, r => new CorpusNote { Id = r.GetGuid(0), Title = r.GetString(1) }).FirstOrDefaultAsync();
                return string.Join(", ", rows.Select(n => n.Id + ":" + n.Title)) + " first=" + first?.Title;
            });
        Exec(run, "query-to-list-empty", null,
            async e => Show((await e.Ctx.Query<CorpusNote>().Where(n => n.Rank > 1).OrderBy(n => n.Title).Take(5).ToListAsync()).Count));
        Exec(run, "query-first-or-default-limits-to-one", null,
            async e => Show(await e.Ctx.Query<CorpusNote>().Where(n => n.Id == a).FirstOrDefaultAsync() is null));
        Exec(run, "query-project-async", null,
            async e => Show((await e.Ctx.Query<CorpusNote>().Where(n => n.Active).ProjectAsync<Guid>([n => n.Id], r => r.GetGuid(0))).Count));
        Exec(run, "query-project-async-without-columns", null,
            async e => Show((await e.Ctx.Query<CorpusNote>().ProjectAsync<Guid>([], r => r.GetGuid(0))).Count));
        Exec(run, "query-projection-async", null,
            async e => Show((await e.Ctx.Query<CorpusNote>().ProjectColumn(n => n.Id).ProjectPredicate(n => n.Rank > 2).Where(n => n.Title == "w").ProjectionAsync(r => r.GetGuid(0))).Count));
        Exec(run, "query-aggregates-async",
            s => s.WhenContains("count(*)", ScriptedResult.OfRows([typeof(long), typeof(long)], [5L, 2L])),
            async e => Rows([await e.Ctx.Query<CorpusNote>().Where(n => n.Rank > 0).AggregateCount().AggregateCountWhere(n => n.Active).AggregatesAsync()]));
        Exec(run, "query-aggregates-async-without-a-row", null,
            async e => Rows([await e.Ctx.Query<CorpusNote>().AggregateCount().AggregatesAsync()]));
        Exec(run, "query-update-async", s => s.WhenContains("UPDATE", ScriptedResult.OfAffected(4)),
            async e => Show(await e.Ctx.Query<CorpusNote>().Set(n => n.Title, "x").Set(n => n.Status, CorpusStatus.Active).Set(n => n.Payload, Jsonb.Parse("{\"k\":1}")).Set(n => n.Body, null).Where(n => n.Id == a).UpdateAsync()));
        Exec(run, "query-update-async-soft", null,
            async e => Show(await e.Ctx.Query<CorpusTask>().SetNow(t => t.UpdatedAt).Where(t => t.TenantId == tenant).UpdateAsync()));
        Exec(run, "query-delete-async-physical", s => s.WhenContains("DELETE", ScriptedResult.OfAffected(2)),
            async e => Show(await e.Ctx.Query<CorpusNote>().Where(n => n.Rank == 1).DeleteAsync()));
        Exec(run, "query-delete-async-soft", null,
            async e => Show(await e.Ctx.Query<CorpusTask>().Where(t => t.Id == a).DeleteAsync()));
        Exec(run, "query-purge-async-predicate", null,
            async e => Show(await e.Ctx.Query<CorpusTask>().Where(t => t.Rank > 5).PurgeAsync()));
        Exec(run, "query-purge-async-by-key-tenant", null,
            async e => Show(await e.Ctx.Query<CorpusTask>().PurgeAsync(ids, tenant)));
        Exec(run, "query-purge-async-by-key-platform", null,
            async e => Show(await e.Ctx.Query<CorpusPlatformItem>().PurgeAsync(ids, null)));
        Exec(run, "query-update-returning-async",
            s => s.WhenContains("RETURNING", ScriptedResult.OfRows([typeof(Guid), typeof(string)], [a, "n"])),
            async e => Rows(await e.Ctx.Query<CorpusNote>().Set(n => n.Rank, 1).Where(n => n.Id == a).UpdateReturningAsync([n => n.Id, n => n.Title])));
        Exec(run, "query-delete-returning-async",
            s => s.WhenContains("RETURNING", ScriptedResult.OfRows([typeof(Guid)], [a], [b])),
            async e => Rows(await e.Ctx.Query<CorpusTask>().Where(t => t.Rank > 1).DeleteReturningAsync([t => t.Id])));

        Exec(run, "query-upsert-do-nothing", s => s.WhenContains("INSERT", ScriptedResult.OfAffected(1)),
            async e => Rows(await e.Ctx.Query<CorpusNote>().UpsertAsync(new Row<CorpusNote>().With(n => n.Id, a).With(n => n.Title, "t").With(n => n.Status, CorpusStatus.Draft).With(n => n.Payload, Jsonb.Parse("{}")).WithNow(n => n.CreatedAt), [n => n.Id], OnConflict.DoNothing)));
        Exec(run, "query-upsert-do-update-returning",
            s => s.WhenContains("RETURNING", ScriptedResult.OfRows([typeof(Guid), typeof(string)], [a, "t"])),
            async e => Rows(await e.Ctx.Query<CorpusNote>().UpsertAsync(new Row<CorpusNote>().With(n => n.Id, a).With(n => n.Title, "t"), [n => n.Id], OnConflict.DoUpdate, [UpsertSet<CorpusNote>.Inserted(n => n.Title), UpsertSet<CorpusNote>.Increment(n => n.Views, 1)], [n => n.Id, n => n.Title])));
        Exec(run, "query-upsert-soft-conflict-with-a-deleted-row-is-refused", s => s.WhenContains("INSERT", ScriptedResult.OfAffected(0)),
            async e => Rows(await e.Ctx.Query<CorpusTask>().UpsertAsync(new Row<CorpusTask>().With(t => t.Id, a).With(t => t.TenantId, tenant).With(t => t.Name, "n"), [t => t.TenantId, t => t.Name], OnConflict.DoUpdate, [UpsertSet<CorpusTask>.Inserted(t => t.Name)])));
        Exec(run, "query-upsert-soft-conflict-with-returning-and-no-row-is-refused", s => s.WhenContains("RETURNING", ScriptedResult.Empty(typeof(Guid))),
            async e => Rows(await e.Ctx.Query<CorpusTask>().UpsertAsync(new Row<CorpusTask>().With(t => t.Id, a).With(t => t.TenantId, tenant).With(t => t.Name, "n"), [t => t.Id], OnConflict.DoUpdate, [UpsertSet<CorpusTask>.Inserted(t => t.Name)], [t => t.Id])));
        Exec(run, "query-upsert-soft-do-nothing-is-never-refused", s => s.WhenContains("INSERT", ScriptedResult.OfAffected(0)),
            async e => Rows(await e.Ctx.Query<CorpusTask>().UpsertAsync(new Row<CorpusTask>().With(t => t.Id, a).With(t => t.TenantId, tenant).With(t => t.Name, "n"), [t => t.Id], OnConflict.DoNothing)));

        Row<CorpusNote> NoteRow(int i) => new Row<CorpusNote>().With(n => n.Id, i % 2 == 0 ? a : b).With(n => n.Title, "t" + i).With(n => n.Rank, i);
        Exec(run, "insert-many-single-statement-without-a-transaction", null,
            async e => Show(await e.Ctx.Query<CorpusNote>().InsertManyAsync([NoteRow(0), NoteRow(1)])));
        Exec(run, "insert-many-chunked-runs-in-its-own-transaction", null,
            async e => Show(await e.Ctx.Query<CorpusNote>().InsertManyAsync([NoteRow(0), NoteRow(1), NoteRow(2), NoteRow(3), NoteRow(4)])), maxBind: 7);
        Exec(run, "insert-many-chunk-boundary-exactly-full", null,
            async e => Show(await e.Ctx.Query<CorpusNote>().InsertManyAsync([NoteRow(0), NoteRow(1), NoteRow(2), NoteRow(3)])), maxBind: 6);
        Exec(run, "insert-many-chunked-with-clock-columns", null,
            async e => Show(await e.Ctx.Query<CorpusNote>().InsertManyAsync([NoteRow(0).WithNow(n => n.CreatedAt), NoteRow(1).WithNow(n => n.CreatedAt), NoteRow(2).WithNow(n => n.CreatedAt)])), maxBind: 6);
        Exec(run, "insert-many-chunked-inside-a-caller-transaction", null,
            async e =>
            {
                await using var uow = await UnitOfWork.BeginAsync(e.Ctx);
                var inserted = await e.Ctx.Query<CorpusNote>().On(uow).InsertManyAsync([NoteRow(0), NoteRow(1), NoteRow(2)]);
                await uow.CommitAsync();
                return Show(inserted);
            }, maxBind: 4);
        Exec(run, "insert-many-chunked-on-a-caller-connection-without-a-transaction", null,
            async e =>
            {
                await using var connection = await e.Source.OpenConnectionAsync();
                return Show(await e.Ctx.Query<CorpusNote>().On(connection).InsertManyAsync([NoteRow(0), NoteRow(1), NoteRow(2)]));
            }, maxBind: 4);
        Exec(run, "insert-many-row-wider-than-the-capacity", null,
            async e => Show(await e.Ctx.Query<CorpusNote>().InsertManyAsync([NoteRow(0)])), maxBind: 2);
        Exec(run, "query-bind-copies-the-parameters-onto-a-command", null,
            async e =>
            {
                var q = e.Ctx.Query<CorpusNote>().Where(n => n.Rank > 1).Where(n => n.Title == "x");
                await using var cmd = e.Source.CreateCommand("SELECT 1");
                q.Bind(cmd);
                return Rows([cmd.Parameters.Cast<DbParameter>().Select(p => (object?)(p.ParameterName + "=" + Show(p.Value))).ToArray()]);
            });
        Exec(run, "query-on-unit-of-work-runs-inside-the-transaction", s => s.WhenContains("count(*)", ScriptedResult.OfScalar(1L)),
            async e =>
            {
                await using var uow = await UnitOfWork.BeginAsync(e.Ctx);
                var count = await e.Ctx.Query<CorpusNote>().On(uow).Where(n => n.Rank > 1).CountAsync();
                var updated = await e.Ctx.Query<CorpusNote>().On(uow.Connection, uow.Transaction).Set(n => n.Rank, 2).Where(n => n.Id == a).UpdateAsync();
                await uow.CommitAsync();
                return Show(count) + " " + Show(updated) + " committed=" + uow.Committed;
            });

        Exec(run, "unit-of-work-locks-and-commit", null,
            async e =>
            {
                await using var uow = await UnitOfWork.BeginAsync(e.Ctx);
                await uow.LockAsync("key-1");
                await uow.LockSharedAsync("key-2");
                await uow.CommitAsync();
                return "committed=" + uow.Committed;
            });
        Exec(run, "unit-of-work-second-commit-is-refused", null,
            async e =>
            {
                await using var uow = await UnitOfWork.BeginAsync(e.Ctx);
                await uow.CommitAsync();
                await uow.CommitAsync();
                return "unreachable";
            });
        Exec(run, "unit-of-work-use-after-dispose-is-refused", null,
            async e =>
            {
                var uow = await UnitOfWork.BeginAsync(e.Ctx);
                await uow.DisposeAsync();
                await uow.DisposeAsync();
                return Show(uow.Connection is null);
            });
        Exec(run, "unit-of-work-null-lock-key-is-refused", null,
            async e =>
            {
                await using var uow = await UnitOfWork.BeginAsync(e.Ctx);
                await uow.LockAsync(null!);
                return "unreachable";
            });
        Exec(run, "unit-of-work-null-context-is-refused", null, async _ =>
        {
            await UnitOfWork.BeginAsync(null!);
            return "unreachable";
        });

        Exec(run, "advisory-lease-acquired-then-released", s => s.WhenContains("pg_try_advisory_lock", ScriptedResult.OfScalar(true)).WhenContains("pg_advisory_unlock", ScriptedResult.OfScalar(true)),
            async e =>
            {
                var lease = await AdvisorySessionLocks.TryLeaseAsync(PostgresProvider.Instance, e.Source, 727274L, CancellationToken.None);
                var held = lease is not null;
                if (lease is not null) await lease.DisposeAsync();
                return "held=" + held;
            });
        Exec(run, "advisory-lease-not-acquired", s => s.WhenContains("pg_try_advisory_lock", ScriptedResult.OfScalar(false)),
            async e => "held=" + (await AdvisorySessionLocks.TryLeaseAsync(PostgresProvider.Instance, e.Source, 1L, CancellationToken.None) is not null));
        Exec(run, "advisory-statements-constants", null, _ => Task.FromResult(DdlText.Statement(AdvisorySessionLocks.TryLock(0)).Text + "\n" + DdlText.Statement(AdvisorySessionLocks.Unlock(0)).Text));
        Exec(run, "lane-default-and-scoped", null, async e =>
        {
            var outside = DbLane.Current;
            using var scope = DbLane.Enter(DbLaneKind.Ops);
            return "outside=" + outside + " inside=" + DbLane.Current + " " + await Task.FromResult("done");
        });
        Exec(run, "ping", s => s.WhenContains("SELECT 1", ScriptedResult.OfScalar(1)),
            async e => "alive=" + await e.Ctx.PingAsync() + " timeout=" + OrmContext.PingTimeoutSeconds);

        Exec(run, "gated-data-source-refusals", null, e =>
        {
            var plain = new RecordingDataSource(e.Log, "plain");
            var gate = new GatedDataSource(PostgresProvider.Instance, plain, plain, plain);
            var lines = new List<string>();
            foreach (var (label, act) in new (string, Action)[]
            {
                ("CreateConnection", () => gate.CreateConnection()),
                ("OpenConnection", () => gate.OpenConnection()),
                ("CreateBatch", () => gate.CreateBatch()),
            })
            {
                try { act(); lines.Add(label + ": no refusal"); }
                catch (Exception ex) { lines.Add(label + ": " + ex.GetType().FullName + ": " + ex.Message); }
            }
            return Task.FromResult(string.Join("\n", lines));
        });
        Exec(run, "gated-data-source-command-refusals", null, async e =>
        {
            var plain = new RecordingDataSource(e.Log, "plain");
            var gate = new GatedDataSource(PostgresProvider.Instance, plain, plain, plain);
            var lines = new List<string>();
            await using var cmd = gate.CreateCommand("SELECT 1");
            foreach (var (label, act) in new (string, Action)[]
            {
                ("Prepare", () => cmd.Prepare()),
                ("ExecuteNonQuery", () => cmd.ExecuteNonQuery()),
                ("ExecuteScalar", () => cmd.ExecuteScalar()),
                ("ExecuteReader", () => cmd.ExecuteReader()),
                ("set Connection", () => cmd.Connection = null),
                ("set Transaction", () => cmd.Transaction = null),
            })
            {
                try { act(); lines.Add(label + ": no refusal"); }
                catch (Exception ex) { lines.Add(label + ": " + ex.GetType().FullName + ": " + ex.Message); }
            }
            lines.Add("Connection=" + (cmd.Connection is null) + " Transaction=" + (cmd.Transaction is null) + " text=" + cmd.CommandText);
            return string.Join("\n", lines);
        });
        Exec(run, "gated-data-source-null-lane-source", null, env =>
        {
            try { _ = new GatedDataSource(PostgresProvider.Instance, null!, null!, null!); return Task.FromResult("accepted"); }
            catch (Exception ex) { return Task.FromResult(ex.GetType().FullName + ": " + ex.Message); }
        });

        TrashCases(run);
        ConstraintCases(run);
    }

    private static void TrashCases(CorpusRun run)
    {
        var tenant = CorpusWorld.Tenant;
        ISoftEntry[] entries = [CorpusWorld.Soft<CorpusTask>(), CorpusWorld.Soft<CorpusPlatformItem>(), CorpusWorld.Soft<CorpusProject>(), CorpusWorld.Soft<CorpusNoKey>()];
        var existing = ScriptedResult.OfRows([typeof(string)], ["corpus_tasks"], ["corpus_platform_items"], ["corpus_projects"]);

        string Page(SoftTrashPage page) =>
            "hasMore=" + page.HasMore + " skipped=[" + string.Join(",", page.SkippedTables) + "] rows=[" + string.Join("; ", page.Rows.Select(r =>
                r.EntityToken + " " + r.Table + " " + r.Id + " " + (r.Label ?? "null") + " " + CorpusFormat.Value(r.ProjectId) + " " + r.DeletedAt.Kind + " actor=" + CorpusFormat.Value(r.ActorUserId) + "/" + (r.ActorKind ?? "null") + " xact=" + CorpusFormat.Value(r.XactId))) + "]";

        Exec(run, "soft-trash-list-with-a-project-filter-and-offset",
            s => s.WhenContains("to_regclass", existing).WhenContains("UNION ALL", ScriptedResult.OfRows([typeof(string), typeof(string), typeof(Guid), typeof(string), typeof(DateTime), typeof(Guid)])),
            async e => Page(await SoftTrashRead.ListAsync(e.Ctx, entries, tenant, new SoftTrashFilter(ProjectId: Project), 10, 5)));
        Exec(run, "soft-trash-list-skips-missing-tables-and-keyless-entries",
            s => s.WhenContains("to_regclass", ScriptedResult.OfRows([typeof(string)], ["corpus_tasks"])).WhenContains("UNION ALL", ScriptedResult.OfRows([typeof(string), typeof(string), typeof(Guid), typeof(string), typeof(DateTime), typeof(Guid)])),
            async e => Page(await SoftTrashRead.ListAsync(e.Ctx, entries, tenant, new SoftTrashFilter(), 0, 10)));
        Exec(run, "soft-trash-list-with-no-listable-entry-runs-no-union",
            s => s.WhenContains("to_regclass", ScriptedResult.Empty(typeof(string))),
            async e => Page(await SoftTrashRead.ListAsync(e.Ctx, entries, tenant, new SoftTrashFilter(), 0, 10)));
        Exec(run, "soft-trash-existing-tables-are-cached-per-data-source",
            s => s.WhenContains("to_regclass", ScriptedResult.OfRows([typeof(string)], ["corpus_tasks"])),
            async e =>
            {
                var first = await SoftTrashRead.ExistingTablesAsync(e.Ctx, entries, CancellationToken.None);
                var second = await SoftTrashRead.ExistingTablesAsync(e.Ctx, entries, CancellationToken.None);
                return "first=[" + string.Join(",", first.OrderBy(t => t, StringComparer.Ordinal)) + "] second=[" + string.Join(",", second.OrderBy(t => t, StringComparer.Ordinal)) + "]";
            });
        Exec(run, "soft-trash-existing-tables-refuses-a-bad-table-name", null,
            async e => Show((await SoftTrashRead.ExistingTablesAsync(e.Ctx, [new TrashBadEntry()], CancellationToken.None)).Count));
    }

    private sealed class TrashBadEntry : ISoftEntry
    {
        public Type ClrType => typeof(CorpusTask);
        public string Table => "Bad Table";
        public string EntityToken => "bad";
        public string KeyColumn => "id";
        public string SoftColumn => "deleted_at";
        public string? TenantColumn => null;
        public bool Platform => true;
        public string? LabelColumn => null;
        public IReadOnlyList<string> Owners => [];
        public IReadOnlyList<string> Unversioned => [];
        public IReadOnlyList<string> Pinned => [];
        public IReadOnlyList<string> StatusColumns => [];
        public string? TypeColumnOfOwner(string ownerColumn) => null;
        public string? JsonNameOfColumn(string column) => null;
        public string? ColumnOfJsonName(string jsonName) => null;
        public TResult Accept<TResult>(ISoftEntryVisitor<TResult> visitor) => throw new NotSupportedException();
    }

    private static void ConstraintCases(CorpusRun run)
    {
        Exec(run, "constraint-columns-from-a-constraint", s => s.WhenContains("pg_constraint", ScriptedResult.OfRows([typeof(string)], ["tenant_id"], ["name"])),
            async e => { var r = await ConstraintColumns.ForAsync(e.Ctx, "uq_corpus_tasks_name"); return r.Name + " [" + string.Join(",", r.Columns) + "]"; });
        Exec(run, "constraint-columns-falls-back-to-an-index", s => s.WhenContains("pg_index", ScriptedResult.OfRows([typeof(string)], ["name"])),
            async e => { var r = await ConstraintColumns.ForAsync(e.Ctx, "ix_corpus_tasks_name"); return r.Name + " [" + string.Join(",", r.Columns) + "]"; });
        Exec(run, "constraint-columns-unknown-name", null,
            async e => { var r = await ConstraintColumns.ForAsync(e.Ctx, "nothing"); return r.Name + " [" + string.Join(",", r.Columns) + "]"; });
        Exec(run, "constraint-columns-empty-and-null-names-run-no-statement", null,
            async e => { var r1 = await ConstraintColumns.ForAsync(e.Ctx, ""); var r2 = await ConstraintColumns.ForAsync(e.Ctx, null); return CorpusFormat.Quote(r1.Name) + " " + r1.Columns.Count + " " + CorpusFormat.Quote(r2.Name) + " " + r2.Columns.Count; });
        Exec(run, "constraint-columns-null-context-is-refused", null,
            async _ => Show((await ConstraintColumns.ForAsync(null!, "x")).Columns.Count));
    }
}
