namespace Neemle.OrmLite.Tests.Corpus;

// The approved deviations that the PostgreSQL lowering of ORML-30 (B43, B44, B48) moves in the corpus goldens.
// Texts are derived by reading the lowering and the SqlWriter spacing, not captured: the capture regenerates
// the goldens and INDEX.md, and this list only documents what moved and why.
internal static class CorpusLoweringDeviations
{
    private const string Msg =
        "Index name % is already held by another relation in the schema of table %: PostgreSQL index names are "
        + "schema-global, so creating it would be skipped and the table would stay without its index. "
        + "Rename the index.";

    private const string UpReason =
        "B44 (ORML-30): the Up block found the total index by its bare name through search_path, so a total index "
        + "of another table made it drop that table's index, and a live name held by another table made "
        + "CREATE ... IF NOT EXISTS skip while the total index was dropped; both indexes are now read through "
        + "pg_index.indrelid of the table, the total index is dropped by oid, and a live name held by another "
        + "relation is refused.";

    private const string DownReason =
        "B44 (ORML-30): the Down block read the live marker and dropped or released the live index by its bare "
        + "name, and recreated the total index with IF NOT EXISTS under a name another table may hold; both "
        + "indexes are now read through pg_index.indrelid of the table, the live index is released by oid, and a "
        + "total name held by another relation is refused.";

    private static CorpusIndex.Deviation ExistingTables() => new(
        "executed/soft-trash-existing-tables-are-cached-per-data-source, "
        + "soft-trash-list-with-a-project-filter-and-offset, soft-trash-list-with-no-listable-entry-runs-no-union "
        + "and soft-trash-list-skips-missing-tables-and-keyless-entries",
        CorpusIndex.DeviationKind.Changed,
        "SELECT t FROM unnest(@tables::text[]) AS t WHERE to_regclass(quote_ident(t)) IS NOT NULL",
        "SELECT t FROM unnest(@tables::text[]) AS t WHERE EXISTS (SELECT 1 FROM pg_class c "
        + "WHERE c.oid = to_regclass(quote_ident(t)) AND c.relkind IN ('p', 'r'))",
        "B48 (ORML-30): to_regclass also resolves a view, a materialized view, a foreign table, a sequence and an "
        + "index, so the existing-tables lookup took them for tables; it now accepts only an ordinary or a "
        + "partitioned table, which also drops foreign tables and materialized views from the answer. "
        + "Parameters are unchanged.");

    private static readonly CorpusIndex.Deviation UpPlainKey = new(
        "ddl-helpers/live-only-up-plain-key",
        CorpusIndex.DeviationKind.Changed,
        "DO $lc$ DECLARE owner_constraint name; BEGIN PERFORM set_config('lock_timeout', '5s', true); IF "
        + "to_regclass('\"uq_samples_name\"') IS NOT NULL THEN CREATE UNIQUE INDEX IF NOT EXISTS "
        + "\"ix_samples_name_live\" ON \"samples\" (\"name\") WHERE \"deleted_at\" IS NULL; COMMENT ON INDEX "
        + "\"ix_samples_name_live\" IS '0200_live_only'; SELECT c.conname INTO owner_constraint FROM "
        + "pg_constraint c WHERE c.conrelid = to_regclass('\"samples\"') AND c.conindid = "
        + "to_regclass('\"uq_samples_name\"') AND c.contype IN ('u', 'p'); IF owner_constraint IS NULL THEN DROP "
        + "INDEX \"uq_samples_name\"; ELSE EXECUTE format('ALTER TABLE \"samples\" DROP CONSTRAINT %I', "
        + "owner_constraint); END IF; ELSE CREATE UNIQUE INDEX IF NOT EXISTS \"ix_samples_name_live\" ON "
        + "\"samples\" (\"name\") WHERE \"deleted_at\" IS NULL; END IF; END $lc$",
        "DO $lc$ DECLARE owner_constraint name; total_index oid; live_index oid; BEGIN PERFORM "
        + "set_config('lock_timeout', '5s', true); SELECT ic.oid INTO total_index FROM pg_index i JOIN pg_class "
        + "ic ON ic.oid = i.indexrelid WHERE i.indrelid = to_regclass('\"samples\"') AND ic.relname = "
        + "'uq_samples_name'; SELECT ic.oid INTO live_index FROM pg_index i JOIN pg_class ic ON ic.oid = "
        + "i.indexrelid WHERE i.indrelid = to_regclass('\"samples\"') AND ic.relname = 'ix_samples_name_live'; IF "
        + "live_index IS NULL AND EXISTS (SELECT 1 FROM pg_class x WHERE x.relname = 'ix_samples_name_live' AND "
        + "x.relnamespace = (SELECT t.relnamespace FROM pg_class t WHERE t.oid = to_regclass('\"samples\"'))) "
        + "THEN RAISE EXCEPTION '" + Msg + "', 'ix_samples_name_live', 'samples'; END IF; IF total_index IS NOT "
        + "NULL THEN CREATE UNIQUE INDEX IF NOT EXISTS \"ix_samples_name_live\" ON \"samples\" (\"name\") WHERE "
        + "\"deleted_at\" IS NULL; COMMENT ON INDEX \"ix_samples_name_live\" IS '0200_live_only'; SELECT "
        + "c.conname INTO owner_constraint FROM pg_constraint c WHERE c.conrelid = to_regclass('\"samples\"') AND "
        + "c.conindid = total_index AND c.contype IN ('u', 'p'); IF owner_constraint IS NULL THEN EXECUTE 'DROP "
        + "INDEX ' || total_index::regclass; ELSE EXECUTE format('ALTER TABLE \"samples\" DROP CONSTRAINT %I', "
        + "owner_constraint); END IF; ELSE CREATE UNIQUE INDEX IF NOT EXISTS \"ix_samples_name_live\" ON "
        + "\"samples\" (\"name\") WHERE \"deleted_at\" IS NULL; END IF; END $lc$",
        UpReason);

    private static readonly CorpusIndex.Deviation UpLoweredKey = new(
        "ddl-helpers/live-only-up-lowered-composite-key-undeclared-live-index",
        CorpusIndex.DeviationKind.Changed,
        "DO $lc$ DECLARE owner_constraint name; BEGIN PERFORM set_config('lock_timeout', '5s', true); IF "
        + "to_regclass('\"uq_samples_name\"') IS NOT NULL THEN CREATE UNIQUE INDEX IF NOT EXISTS "
        + "\"ix_samples_name_live\" ON \"samples\" (lower(\"name\"), \"scope\") WHERE \"deleted_at\" IS NULL; "
        + "COMMENT ON INDEX \"ix_samples_name_live\" IS '0200_live_only'; SELECT c.conname INTO owner_constraint "
        + "FROM pg_constraint c WHERE c.conrelid = to_regclass('\"samples\"') AND c.conindid = "
        + "to_regclass('\"uq_samples_name\"') AND c.contype IN ('u', 'p'); IF owner_constraint IS NULL THEN DROP "
        + "INDEX \"uq_samples_name\"; ELSE EXECUTE format('ALTER TABLE \"samples\" DROP CONSTRAINT %I', "
        + "owner_constraint); END IF; ELSE CREATE UNIQUE INDEX IF NOT EXISTS \"ix_samples_name_live\" ON \"samples\" "
        + "(lower(\"name\"), \"scope\") WHERE \"deleted_at\" IS NULL; END IF; END $lc$",
        "DO $lc$ DECLARE owner_constraint name; total_index oid; live_index oid; BEGIN PERFORM "
        + "set_config('lock_timeout', '5s', true); SELECT ic.oid INTO total_index FROM pg_index i JOIN pg_class ic "
        + "ON ic.oid = i.indexrelid WHERE i.indrelid = to_regclass('\"samples\"') AND ic.relname = "
        + "'uq_samples_name'; SELECT ic.oid INTO live_index FROM pg_index i JOIN pg_class ic ON ic.oid = "
        + "i.indexrelid WHERE i.indrelid = to_regclass('\"samples\"') AND ic.relname = 'ix_samples_name_live'; IF "
        + "live_index IS NULL AND EXISTS (SELECT 1 FROM pg_class x WHERE x.relname = 'ix_samples_name_live' AND "
        + "x.relnamespace = (SELECT t.relnamespace FROM pg_class t WHERE t.oid = to_regclass('\"samples\"'))) THEN "
        + "RAISE EXCEPTION '" + Msg + "', 'ix_samples_name_live', 'samples'; END IF; IF total_index IS NOT NULL THEN "
        + "CREATE UNIQUE INDEX IF NOT EXISTS \"ix_samples_name_live\" ON \"samples\" (lower(\"name\"), \"scope\") "
        + "WHERE \"deleted_at\" IS NULL; COMMENT ON INDEX \"ix_samples_name_live\" IS '0200_live_only'; SELECT "
        + "c.conname INTO owner_constraint FROM pg_constraint c WHERE c.conrelid = to_regclass('\"samples\"') AND "
        + "c.conindid = total_index AND c.contype IN ('u', 'p'); IF owner_constraint IS NULL THEN EXECUTE 'DROP "
        + "INDEX ' || total_index::regclass; ELSE EXECUTE format('ALTER TABLE \"samples\" DROP CONSTRAINT %I', "
        + "owner_constraint); END IF; ELSE CREATE UNIQUE INDEX IF NOT EXISTS \"ix_samples_name_live\" ON \"samples\" "
        + "(lower(\"name\"), \"scope\") WHERE \"deleted_at\" IS NULL; END IF; END $lc$",
        UpReason);

    private static readonly CorpusIndex.Deviation DownPlainKey = new(
        "ddl-helpers/live-only-down-plain-key-declared-live-index",
        CorpusIndex.DeviationKind.Changed,
        "DO $lc$ DECLARE duplicate_key text; BEGIN PERFORM set_config('lock_timeout', '5s', true); IF "
        + "coalesce(obj_description(to_regclass('\"ix_samples_name_live\"'), 'pg_class'), '') = '0200_live_only' "
        + "THEN SELECT concat_ws(', ', \"name\"::text) INTO duplicate_key FROM \"samples\" WHERE \"name\" IS NOT "
        + "NULL GROUP BY \"name\" HAVING count(*) > 1 LIMIT 1; IF duplicate_key IS NOT NULL THEN RAISE EXCEPTION "
        + "'cannot recreate unique index uq_samples_name on samples (name): duplicate key % exists, nothing was "
        + "deleted', quote_literal(duplicate_key); END IF; CREATE UNIQUE INDEX IF NOT EXISTS \"uq_samples_name\" "
        + "ON \"samples\" (\"name\"); COMMENT ON INDEX \"ix_samples_name_live\" IS NULL; END IF; END $lc$",
        "DO $lc$ DECLARE duplicate_key text; total_index oid; live_index oid; BEGIN PERFORM "
        + "set_config('lock_timeout', '5s', true); SELECT ic.oid INTO live_index FROM pg_index i JOIN pg_class "
        + "ic ON ic.oid = i.indexrelid WHERE i.indrelid = to_regclass('\"samples\"') AND ic.relname = "
        + "'ix_samples_name_live'; SELECT ic.oid INTO total_index FROM pg_index i JOIN pg_class ic ON ic.oid = "
        + "i.indexrelid WHERE i.indrelid = to_regclass('\"samples\"') AND ic.relname = 'uq_samples_name'; IF "
        + "coalesce(obj_description(live_index, 'pg_class'), '') = '0200_live_only' THEN SELECT concat_ws(', ', "
        + "\"name\"::text) INTO duplicate_key FROM \"samples\" WHERE \"name\" IS NOT NULL GROUP BY \"name\" "
        + "HAVING count(*) > 1 LIMIT 1; IF duplicate_key IS NOT NULL THEN RAISE EXCEPTION 'cannot recreate "
        + "unique index uq_samples_name on samples (name): duplicate key % exists, nothing was deleted', "
        + "quote_literal(duplicate_key); END IF; IF total_index IS NULL AND EXISTS (SELECT 1 FROM pg_class x "
        + "WHERE x.relname = 'uq_samples_name' AND x.relnamespace = (SELECT t.relnamespace FROM pg_class t WHERE "
        + "t.oid = to_regclass('\"samples\"'))) THEN RAISE EXCEPTION '" + Msg + "', 'uq_samples_name', "
        + "'samples'; END IF; CREATE UNIQUE INDEX IF NOT EXISTS \"uq_samples_name\" ON \"samples\" (\"name\"); "
        + "EXECUTE format('COMMENT ON INDEX %s IS NULL', live_index::regclass); END IF; END $lc$",
        DownReason);

    private static readonly CorpusIndex.Deviation DownLoweredKey = new(
        "ddl-helpers/live-only-down-lowered-composite-key-undeclared-live-index",
        CorpusIndex.DeviationKind.Changed,
        "DO $lc$ DECLARE duplicate_key text; BEGIN PERFORM set_config('lock_timeout', '5s', true); IF "
        + "coalesce(obj_description(to_regclass('\"ix_samples_name_live\"'), 'pg_class'), '') = '0200_live_only' "
        + "THEN SELECT concat_ws(', ', lower(\"name\")::text, \"scope\"::text) INTO duplicate_key FROM "
        + "\"samples\" WHERE \"name\" IS NOT NULL AND \"scope\" IS NOT NULL GROUP BY lower(\"name\"), \"scope\" "
        + "HAVING count(*) > 1 LIMIT 1; IF duplicate_key IS NOT NULL THEN RAISE EXCEPTION 'cannot recreate "
        + "unique index uq_samples_name on samples (lower(name), scope): duplicate key % exists, nothing was "
        + "deleted', quote_literal(duplicate_key); END IF; CREATE UNIQUE INDEX IF NOT EXISTS \"uq_samples_name\" "
        + "ON \"samples\" (lower(\"name\"), \"scope\"); DROP INDEX \"ix_samples_name_live\"; END IF; END $lc$",
        "DO $lc$ DECLARE duplicate_key text; total_index oid; live_index oid; BEGIN PERFORM "
        + "set_config('lock_timeout', '5s', true); SELECT ic.oid INTO live_index FROM pg_index i JOIN pg_class "
        + "ic ON ic.oid = i.indexrelid WHERE i.indrelid = to_regclass('\"samples\"') AND ic.relname = "
        + "'ix_samples_name_live'; SELECT ic.oid INTO total_index FROM pg_index i JOIN pg_class ic ON ic.oid = "
        + "i.indexrelid WHERE i.indrelid = to_regclass('\"samples\"') AND ic.relname = 'uq_samples_name'; IF "
        + "coalesce(obj_description(live_index, 'pg_class'), '') = '0200_live_only' THEN SELECT concat_ws(', ', "
        + "lower(\"name\")::text, \"scope\"::text) INTO duplicate_key FROM \"samples\" WHERE \"name\" IS NOT "
        + "NULL AND \"scope\" IS NOT NULL GROUP BY lower(\"name\"), \"scope\" HAVING count(*) > 1 LIMIT 1; IF "
        + "duplicate_key IS NOT NULL THEN RAISE EXCEPTION 'cannot recreate unique index uq_samples_name on "
        + "samples (lower(name), scope): duplicate key % exists, nothing was deleted', "
        + "quote_literal(duplicate_key); END IF; IF total_index IS NULL AND EXISTS (SELECT 1 FROM pg_class x "
        + "WHERE x.relname = 'uq_samples_name' AND x.relnamespace = (SELECT t.relnamespace FROM pg_class t WHERE "
        + "t.oid = to_regclass('\"samples\"'))) THEN RAISE EXCEPTION '" + Msg + "', 'uq_samples_name', "
        + "'samples'; END IF; CREATE UNIQUE INDEX IF NOT EXISTS \"uq_samples_name\" ON \"samples\" "
        + "(lower(\"name\"), \"scope\"); EXECUTE 'DROP INDEX ' || live_index::regclass; END IF; END $lc$",
        DownReason);

    internal static readonly CorpusIndex.Deviation[] All =
    [
        UpPlainKey,
        UpLoweredKey,
        DownPlainKey,
        DownLoweredKey,
        ExistingTables(),
    ];
}
