namespace Neemle.OrmLite.Postgres;

internal static class PostgresDdlDataLiterals
{
    internal const string MaterializedViewKind = "MATERIALIZED VIEW";

    internal const string UsingKeyword = "USING";

    internal const string ConcurrentlyKeyword = "CONCURRENTLY";

    internal const string InvertedAccessMethod = "gin";

    internal const string JsonPathContainmentClass = "jsonb_path_ops";

    internal const string TrigramTextClass = "gin_trgm_ops";

    internal const string LockTimeoutSetting = "lock_timeout";

    internal const string LockTimeoutValue = "5s";

    // ORML-433, ORML-426: the variables of the conversion of a key's delete action and what it refuses, by key and
    // table (RAISE fills the two % in order). The catalogue column of the update action and the letter of SET DEFAULT.
    internal const string ConvertUpdateVariable = "update_action";

    internal const string ConvertPlainVariable = "plain";

    internal const string UpdateActionColumn = "c.confupdtype";

    internal const string SetDefaultCode = "d";

    internal const string ConvertNotPlainMessage =
        "cannot convert the delete action of foreign key % of table %: the key is MATCH FULL, DEFERRABLE or NOT VALID, "
        + "which the rewritten key cannot state, so the conversion would drop it. Nothing was changed; rewrite the key "
        + "with a migration of your own (MigrationBuilder.Raw).";

    internal const string ConvertSetDefaultMessage =
        "cannot convert the delete action of foreign key % of table %: its ON UPDATE action is SET DEFAULT, which the "
        + "rewritten key cannot state. Nothing was changed; rewrite the key with a migration of your own "
        + "(MigrationBuilder.Raw).";

    internal const string ListSeparator = ", ";

    internal const string ExpressionTerm = "<expression>";

    internal const string TempSchema = "pg_temp";

    internal const string DriftCurrent = "current_index";

    internal const string DriftProbeName = "orm_ix_check";

    internal const string DriftLivePrefix = "live_prefix";

    internal const string DriftProbePrefix = "probe_prefix";

    internal const string IndexOfTable = "pg_index i JOIN pg_class ic ON ic.oid = i.indexrelid";

    internal const string IndexWithTable =
        "pg_index i JOIN pg_class ic ON ic.oid = i.indexrelid JOIN pg_class t ON t.oid = i.indrelid "
        + "JOIN pg_namespace n ON n.oid = t.relnamespace";

    internal const string PartitionedIndexKind = "I";

    internal const string PartitionedTableKind = "p";

    internal const string OnlineIndexParameter = "index_name";

    internal const string OnlineTableParameter = "table_name";

    internal const string OnlineIndexState =
        "SELECT t.relkind::text, x.oid IS NOT NULL, i.indisvalid, o.relname::text, i.indrelid = t.oid"
        + " FROM pg_catalog.pg_class t"
        + " LEFT JOIN pg_catalog.pg_class x ON x.relnamespace = t.relnamespace AND x.relname = @index_name"
        + " LEFT JOIN pg_catalog.pg_index i ON i.indexrelid = x.oid"
        + " LEFT JOIN pg_catalog.pg_class o ON o.oid = i.indrelid"
        + " WHERE t.oid = pg_catalog.to_regclass(pg_catalog.quote_ident(@table_name))";

    internal const string RunLockWait =
        "do $$ declare deadline pg_catalog.timestamptz := (pg_catalog.clock_timestamp()) OPERATOR(pg_catalog.+)"
        + " (case when (pg_catalog.current_setting('lock_timeout')::pg_catalog.interval) OPERATOR(pg_catalog.=)"
        + " ('0'::pg_catalog.interval) then null"
        + " else pg_catalog.make_interval(0, 0, 0, 0, 0, 0, extract(epoch from"
        + " pg_catalog.current_setting('lock_timeout')::pg_catalog.interval)::pg_catalog.float8) end);"
        + " begin loop begin set local lock_timeout = '100ms';"
        + " if ((deadline) OPERATOR(pg_catalog.-) (pg_catalog.clock_timestamp())) OPERATOR(pg_catalog.<)"
        + " ('100ms'::pg_catalog.interval) then perform pg_catalog.set_config('lock_timeout', (greatest(1,"
        + " pg_catalog.ceil(extract(milliseconds from (deadline) OPERATOR(pg_catalog.-) (pg_catalog.clock_timestamp()))))"
        + "::pg_catalog.int4::pg_catalog.text) OPERATOR(pg_catalog.||) ('ms'), true); end if;"
        + " perform pg_catalog.pg_advisory_lock({0}); exit;"
        + " exception when lock_not_available then"
        + " if (pg_catalog.clock_timestamp()) OPERATOR(pg_catalog.>=) (deadline) then raise; end if; end;"
        + " commit; end loop; end $$";

    internal const string DriftOnOnly = " ON ONLY ";

    internal const string DriftProbeTable = "CREATE TEMP TABLE {0} (LIKE {1})";

    internal const string IndexNameTakenMessage =
        "Index name % is already held by another relation in the schema of table %: PostgreSQL index names are "
        + "schema-global, so creating it would be skipped and the table would stay without its index. "
        + "Rename the index.";

    internal const string DriftDropProbe = "DROP TABLE pg_temp.\"orm_ix_check\"";

    internal const string TotalIndexVariable = "total_index";

    internal const string LiveIndexVariable = "live_index";

    internal const string DropTotalByOid = "EXECUTE 'DROP INDEX ' || total_index::regclass";

    internal const string DropLiveByOid = "EXECUTE 'DROP INDEX ' || live_index::regclass";

    internal const string CommentLiveNullTemplate = "COMMENT ON INDEX %s IS NULL";

    internal const string DriftDropCurrent = "EXECUTE 'DROP INDEX ' || current_index::regclass";

    internal const string DriftUsing = " USING ";

    internal const string DriftHead = "CREATE INDEX ";

    internal const string DriftHeadUnique = "CREATE UNIQUE INDEX ";

    internal const string DriftOn = " ON ";

    internal const string RecreateIndexMessage =
        "cannot recreate unique index {0} on {1} ({2}): duplicate key % exists, nothing was deleted";

    internal const string DropSoftColumnMessage =
        "cannot drop {0} from {1}: % soft-deleted row(s) would read as live";

    internal const string CatalogSchema = "pg_catalog.";

    // The variable that holds the relkind of a relation in a generated block, and its words for a message (ORML-387,
    // ORML-388).
    internal const string KindVariable = "found_kind";

    internal const string RelationKindWord =
        "CASE " + KindVariable + " WHEN 'r' THEN 'a table' WHEN 'p' THEN 'a partitioned table' WHEN 'v' THEN 'a view'"
        + " WHEN 'm' THEN 'a materialized view' WHEN 'i' THEN 'an index'"
        + " WHEN 'I' THEN 'a partitioned index' WHEN 'S' THEN 'a sequence' WHEN 'c' THEN 'a composite type'"
        + " WHEN 'f' THEN 'a foreign table' WHEN 't' THEN 'a TOAST table'"
        + " ELSE 'a relation of kind ' || " + KindVariable + " END";

    internal const string LockTableTemplate = "LOCK TABLE ONLY {0} IN ACCESS EXCLUSIVE MODE";

    internal const string RenameKindMessage =
        "cannot rename %: it is %, and RenameTable renames tables only "
        + "(a table, a partitioned table or a partition); nothing was changed";

    internal const string RenameMovedMessage =
        "cannot rename %: while the rename waited for its lock the name came to belong to another relation, "
        + "so nothing was renamed";

    internal const string SequenceMarkerPrefix = "ormlite:created:";

    internal const string SequenceKindMessage =
        "cannot create sequence %: a relation of that name already exists and it is %, not a sequence; "
        + "nothing was created";

    internal const string LoweredKeyTerm = "lower({0})";

    internal const string CollisionLoopTemplate =
        "FOR r IN SELECT ic.relname::text AS idx, c.conname::text AS con FROM pg_index i JOIN pg_class ic ON ic.oid = i.indexrelid"
        + " LEFT JOIN pg_constraint c ON c.conindid = i.indexrelid AND c.contype IN ('u', 'p')"
        + " WHERE i.indrelid = to_regclass({0}) AND i.indisunique AND i.indpred IS NULL AND i.indexprs IS NULL"
        + " AND i.indnkeyatts = {1}"
        + " AND (SELECT count(*) FROM unnest(i.indkey::int2[]) WITH ORDINALITY AS k(attnum, ord)"
        + " JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = k.attnum"
        + " WHERE k.ord <= i.indnkeyatts AND a.attname = ANY (ARRAY[{2}])) = {1}"
        + " LOOP RAISE EXCEPTION 'Live-only index % on table % over columns (%) cannot take effect: % % is unique over the same columns without a live-row predicate',"
        + " {3}, {4}, {5},"
        + " CASE WHEN r.con IS NULL THEN 'index' ELSE 'constraint' END, COALESCE(r.con, r.idx)"
        + " USING HINT = 'Convert it with an explicit migration: create the partial index, then drop the total one.';"
        + " END LOOP";

    internal const string ServerVersionQuery = "SELECT current_setting('server_version_num')";

    internal const string DropOwnerConstraintTemplate = "ALTER TABLE {0} DROP CONSTRAINT %I";
}
