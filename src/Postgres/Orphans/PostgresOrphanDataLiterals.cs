namespace Neemle.OrmLite.Postgres;

internal static class PostgresOrphanDataLiterals
{
    internal const string CatalogAcquire = "SELECT pg_catalog.current_schemas(true)";

    internal const string CatalogResolve =
        "SELECT c.oid::bigint,pg_catalog.format('%I.%I',n.nspname,c.relname), "
        + "c.relkind='r' AND c.relpersistence='p' AND NOT c.relrowsecurity AND NOT c.relhasrules "
        + "AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_inherits i "
        + "WHERE i.inhrelid=c.oid OR i.inhparent=c.oid) "
        + "AND pg_catalog.current_setting('session_replication_role')='origin' "
        + "FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace "
        + "WHERE c.oid=pg_catalog.to_regclass(@owner)";

    internal const string CatalogLock = "LOCK TABLE ONLY ";

    internal const string CatalogLockMode = " IN SHARE UPDATE EXCLUSIVE MODE";

    internal const string CatalogColumns =
        "SELECT a.attname,pg_catalog.format_type(a.atttypid,a.atttypmod),NOT a.attnotnull, "
        + "EXISTS(SELECT 1 FROM pg_catalog.pg_constraint k WHERE k.conrelid=a.attrelid "
        + "AND k.contype='p' AND k.conkey=ARRAY[a.attnum]), "
        + "a.attidentity<>'' OR a.attgenerated<>'',a.atthasdef,d.adbin::pg_catalog.text "
        + "FROM pg_catalog.pg_attribute a LEFT JOIN pg_catalog.pg_attrdef d "
        + "ON d.adrelid=a.attrelid AND d.adnum=a.attnum "
        + "WHERE a.attrelid=@owner::pg_catalog.oid AND a.attnum>0 "
        + "AND NOT a.attisdropped ORDER BY a.attnum LIMIT 257";

    internal const string CatalogOwner =
        "SELECT c.confrelid::bigint,p.attname FROM pg_catalog.pg_constraint c "
        + "JOIN pg_catalog.pg_attribute a ON a.attrelid=c.conrelid AND c.conkey=ARRAY[a.attnum] "
        + "JOIN pg_catalog.pg_attribute p ON p.attrelid=c.confrelid AND c.confkey=ARRAY[p.attnum] "
        + "WHERE c.conrelid=@owner::pg_catalog.oid AND c.contype='f' AND c.convalidated "
        + "AND a.attname=@column LIMIT 2";

    internal const string CatalogIncoming =
        "SELECT confdeltype::pg_catalog.text,confupdtype::pg_catalog.text "
        + "FROM pg_catalog.pg_constraint WHERE confrelid=@owner::pg_catalog.oid AND contype='f' LIMIT 257";

    internal const string CatalogPlainEffects =
        "SELECT 1 FROM pg_catalog.pg_constraint "
        + "WHERE conrelid=@owner::pg_catalog.oid AND contype='c' LIMIT 1";

    internal const string CatalogIndexEffects =
        "SELECT i.indexprs IS NOT NULL,i.indpred::pg_catalog.text,EXISTS(SELECT 1 FROM "
        + "pg_catalog.unnest(i.indclass::pg_catalog.oid[]) classes(opclass) "
        + "JOIN pg_catalog.pg_opclass o ON o.oid=classes.opclass "
        + "JOIN pg_catalog.pg_namespace n ON n.oid=o.opcnamespace "
        + "WHERE n.nspname<>'pg_catalog'),a.attnum,a.atttypid::pg_catalog.int8,a.atttypmod, "
        + "a.attcollation::pg_catalog.int8 FROM pg_catalog.pg_index i "
        + "LEFT JOIN pg_catalog.pg_attribute a ON a.attrelid=i.indrelid AND a.attname=@soft "
        + "AND NOT a.attisdropped WHERE i.indrelid=@owner::pg_catalog.oid "
        + "ORDER BY i.indexrelid LIMIT 257";

    internal const string CatalogUserTriggers =
        "SELECT 1 FROM pg_catalog.pg_trigger t WHERE t.tgrelid=@owner::pg_catalog.oid AND NOT t.tgisinternal LIMIT 1";

    internal const string CatalogInternalTriggers =
        "SELECT 1 FROM pg_catalog.pg_trigger t JOIN pg_catalog.pg_proc p ON p.oid=t.tgfoid "
        + "JOIN pg_catalog.pg_namespace n ON n.oid=p.pronamespace "
        + "LEFT JOIN pg_catalog.pg_constraint c ON c.oid=t.tgconstraint "
        + "WHERE t.tgrelid=@owner::pg_catalog.oid AND t.tgisinternal AND NOT "
        + "(t.tgenabled='O' AND c.contype='f' AND c.convalidated "
        + "AND n.nspname='pg_catalog' AND pg_catalog.starts_with(p.proname,'RI_FKey_')) LIMIT 1";

    internal const string RowLockSuffix = " FOR UPDATE";

    internal const string EmptyTextDatum = "4 [ 16 0 0 0 ]";

    internal const string EmptyJsonDatum = "8 [ 32 0 0 0 0 0 0 32 ]";

    internal const string ZeroDatum = "{0} [ 0 0 0 0 0 0 0 0 ]";

    internal const string ConstNode =
        "{{CONST :consttype {0} :consttypmod -1 :constcollid {1} :constlen {2} :constbyval {3} "
        + ":constisnull false :location -1 :constvalue {4}}}";

    internal const string CoercionNode =
        "{{FUNCEXPR :funcid {0} :funcresulttype {1} :funcretset false :funcvariadic false "
        + ":funcformat 2 :funccollid 0 :inputcollid 0 :args ({2}) :location -1}}";

    internal const string LiveNullTest =
        "{{NULLTEST :arg {{VAR :varno 1 :varattno {0} :vartype {1} :vartypmod {2} "
        + ":varcollid {3} :varnullingrels (b) :varlevelsup 0 "
        + ":varreturningtype 0 :varnosyn 1 :varattnosyn {0} :location -1}} "
        + ":nulltesttype 0 :argisrow false :location -1}}";
}
