using System.Reflection;
using System.Runtime.CompilerServices;

namespace Neemle.OrmLite.Tests.Corpus;

public sealed record SurfaceMember(string Type, string Key);

public static class CorpusSurface
{
    private static readonly (Type Type, bool Internal)[] Types =
    [
        (typeof(Query<>), false),
        (typeof(Row<>), false),
        (typeof(UpsertSet<>), false),
        (typeof(UpsertSet), false),
        (typeof(Db), false),
        (typeof(LikePattern), false),
        (typeof(MigrationBuilder), false),
        (typeof(TableBuilder), false),
        (typeof(Migration), false),
        (typeof(ForeignKeyActionDdl), false),
        (typeof(LiveOnlyConversionDdl), false),
        (typeof(SoftDeleteColumnDdl), false),
        (typeof(SoftDeleteSql), false),
        (typeof(SoftTrashRead), false),
        (typeof(ConstraintColumns), false),
        (typeof(AdvisorySessionLocks), false),
        (typeof(UnitOfWork), false),
        (typeof(OrmContext), false),
        (typeof(DbActor), false),
        (typeof(DbLane), false),
        (typeof(GatedDataSource), false),
        (typeof(OrmEnum), false),
        (typeof(DbExtensions), false),
        (typeof(InsertManyChunks), true),
        (typeof(ConflictGuard), true),
    ];

    public static readonly IReadOnlyDictionary<string, string> Exclusions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Query.IncludingVersions/0"] =
            "the read switch of the row versions; it needs a table created in ORM mode, which the corpus world has none of; "
            + "its text on both dialects, its refusals and its equivalence with the QueryScope flag are pinned by QueryScopeMatrixTests",
        ["Query.BuildSelect/0"] = "internal tree builder beneath CompileSelect; the corpus pins the text it compiles to and QueryTreeTests pin the tree",
        ["Query.GraphSnapshot/0"] =
            "internal graph-state capture beneath ToGraphListAsync; emits no SQL; "
            + "paging, masks and ownership pinned by GraphReadTests, metadata validation by GraphBindingTests",
        ["Query.JoinSnapshot/0"] =
            "internal join-source capture beneath AsJoinSource; emits no SQL; joined SQL, layout and refusals "
            + "pinned by JoinCompilerSqlTests, JoinCompilerLayoutTests and JoinCaptureStateTests",
        ["Query.GraphFirstSnapshot/0"] =
            "internal first-root state capture beneath ordinary and policy FirstOrDefaultAsync; emits no SQL; "
            + "Take(0), order/offset and bindings witnessed by main54 narrow-sqlite (39 checks); "
            + "policy reads and visibility retained in ReadCases and BindingCases",
        ["Query.BuildProject/1"] = "internal tree builder beneath CompileProject; the corpus pins the text it compiles to and QueryTreeTests pin the tree",
        ["Query.BuildProjection/0"] = "internal tree builder beneath CompileProjection; the corpus pins the text it compiles to and QueryTreeTests pin the tree",
        ["Query.BuildAggregates/0"] = "internal tree builder beneath CompileAggregates; the corpus pins the text it compiles to and QueryTreeTests pin the tree",
        ["Query.BuildScalar/1"] =
            "internal tree builder beneath CompileScalar; the clause-free text is pinned by the executed "
            + "query-scalar-soft and query-scalar-null-answer-is-the-default entries and the ordered text by "
            + "ScalarRenderingTests",
        ["Query.CompileScalar/1"] =
            "the statement ScalarAsync runs; the clause-free text is pinned by the executed "
            + "query-scalar-soft and query-scalar-null-answer-is-the-default entries, which run through it, "
            + "and the order and offset text on both providers by ScalarRenderingTests",
        ["Query.RenderScalar/1"] =
            "text of CompileScalar; pinned by the same executed entries and by ScalarRenderingTests on both providers",
        ["Query.BuildView/2"] = "internal tree builder beneath AsView; the corpus pins the CREATE VIEW text it compiles to in ddl-builder/create-view-* and view-over-a-join-and-an-aggregate",
        ["Query.Definition/1"] = "internal factory of the provider-bound query that MigrationBuilder.From returns; its use is pinned by every ddl-builder view entry",
        ["Query.get_SourceTable/0"] = "internal accessor read only by ViewColumns; the table it names is pinned by ddl-builder/create-view-over-a-filtered-query",
        ["Query.get_State/0"] = "internal accessor read only by ViewColumns; the scope it carries is pinned by ddl-builder/view-over-a-join-and-an-aggregate",
        ["Query.get_Translator/0"] = "internal accessor read only by ViewColumns; the predicates it translates are pinned by ddl-builder/view-over-a-join-and-an-aggregate",
        ["Query.get_WhereTerms/0"] = "node-tree accessor beside WhereClauses; the terms it exposes are the ones WhereClauses renders, pinned by query-read/select-render-is-repeatable-and-exposes-the-where-terms",
        ["ConstraintColumns..ctor/2"] = "record constructor of the result type; the type emits no text, ConstraintColumns.ForAsync is pinned by the executed/constraint-columns-* transcripts",
        ["OrmContext.MigrateAsync/1"] = "applies the contributions the generated assemblies registered through MigrationRunner.RunAsync; MigrateAsyncTests apply them",
        ["OrmContext.MigrateAsync/2"] = "forwards explicit contributions to MigrationRunner.RunAsync; MigrateAsyncTests apply them",
        ["OrmContext.ForReads/0"] = "returns the context over the configured read replica; emits no text of its own, its queries render as the context's; routing and the refusals before IO are pinned by the Unit and Integration tier ReplicaReadTests (ORML-131)",
        ["UnitOfWork.BeginAsync/3"] = "begins the unit with the caller's isolation level through the provider's level-taking BeginTransactionAsync; emits no text of its own (the driver's BEGIN); the level reaching the server and the refusals are pinned by the Unit and Integration tier IsolationTests (ORML-129)",
        ["InsertManyChunks.RunAsync/5"] = "internal runner reached only through Query.InsertManyAsync; its transcripts are the executed/insert-many-* entries",
        ["ConflictGuard.RequireDefined/1"] = "internal guard reached through Query.RenderUpsert; the message is pinned by refusals/upsert-with-an-undefined-conflict-action",
        ["ConflictGuard.RequireTarget/2"] = "internal guard reached through Query.RenderUpsert; the message is pinned by refusals/upsert-update-without-a-target",
        ["MigrationBuilder.Add/1"] = "appends an already built operation node; the nodes it receives are the ones the typed methods build, pinned by Nodes/DdlOperationTests",
        ["MigrationBuilder.CreateIndexConcurrently/3"] =
            "a concurrently built index (ORML-599); the corpus predates it, its node and argument refusals are pinned by the Unit tier OnlineBuilderTests and its unit-shape refusals by OnlineUnitTests",
        ["MigrationBuilder.CreateUniqueIndexConcurrently/3"] =
            "the unique form of a concurrently built index (ORML-599); the corpus predates it, its node and argument refusals are pinned by the Unit tier OnlineBuilderTests and its unit-shape refusals by OnlineUnitTests",
        ["MigrationBuilder.AlterColumn/3"] =
            "change a column's type, default and nullability (ORML-282); the corpus predates it, its text on PostgreSQL and its SQLite plan are pinned by the Unit tier AlterColumnBuilderTests and AlterColumnSqlitePlanTests and its behaviour on SQLite and PostgreSQL by the Integration tier AlterColumnScenario",
        ["MigrationBuilder.AddDecimalColumn/6"] = "typed decimal column; the corpus predates typed columns, text pinned by Nodes/DdlOperationTests",
        ["MigrationBuilder.DropForeignKey/2"] = "typed inverse of AddForeignKey added with the reversibility classifier, pinned by Nodes/MigrationReversibilityTests",
        ["MigrationBuilder.RenameTable/2"] = "typed table rename (ORML-287); the corpus predates it, text and engine behaviour pinned by Unit/Migrations/RenameAndSequenceRenderingTests, RenameTableHistoryGuardTests and Integration/Migrations/RenameTableTests, RenameTableHistoryTests",
        ["MigrationBuilder.CreateSequence/4"] = "typed sequence creation, PostgreSQL only (ORML-287); the corpus predates it, text pinned by Unit/Migrations/RenameAndSequenceRenderingTests, refusal by RenameAndSequenceRefusalTests, engine behaviour by Integration/Migrations/SequenceTests and SequenceRefusedOnSqliteTests",
        ["MigrationBuilder.DropSequence/2"] = "typed sequence removal, PostgreSQL only (ORML-287); the corpus predates it, text pinned by Unit/Migrations/RenameAndSequenceRenderingTests, refusal by RenameAndSequenceRefusalTests, engine behaviour by Integration/Migrations/SequenceTests and SequenceRefusedOnSqliteTests",
        ["MigrationBuilder.AddForeignKeyWithActions/8"] =
            "foreign key over one column with referential actions and the ifNotExists guard (ORML-278, ORML-277; named so by ORML-379: AddForeignKey stays the five-string member of the published package alone); the corpus predates it, its text is pinned by the Unit tier ForeignKeyBuilderTests and ForeignKeyRenderingTests and its behaviour on SQLite and PostgreSQL by the Integration tier ForeignKeyActionScenario; the guard (ORML-277) by the Unit tier ConstraintGuardBuilderTests, ConstraintGuardPostgresTests and ConstraintGuardSqliteTests and the Integration tier ConstraintGuardScenario",
        ["MigrationBuilder.AddCompositeForeignKey/8"] =
            "foreign key over a list of columns with referential actions and the ifNotExists guard (ORML-278, ORML-277; named so by ORML-379); the corpus predates it, its text is pinned by the Unit tier ForeignKeyBuilderTests and ForeignKeyRenderingTests and its behaviour on SQLite and PostgreSQL by the Integration tier ForeignKeyActionScenario; the guard (ORML-277) by the Unit tier ConstraintGuardBuilderTests, ConstraintGuardPostgresTests and ConstraintGuardSqliteTests and the Integration tier ConstraintGuardScenario",
        ["MigrationBuilder.DropForeignKeyGuarded/3"] =
            "drop of a foreign key with ifExists stated (ORML-277; named so by ORML-379: DropForeignKey stays the two-string member of the published package alone); the corpus predates it, its text pinned by the Unit tier ConstraintGuardRenderingTests and its behaviour on SQLite and PostgreSQL by the Integration tier ConstraintGuardScenario",
        ["MigrationBuilder.DropConstraint/3"] =
            "drop of a named constraint of any kind with ifExists stated (ORML-277); the corpus predates it, its text pinned by the Unit tier ConstraintGuardRenderingTests and its SQLite plan by ConstraintGuardSqliteTests, its behaviour on SQLite and PostgreSQL by the Integration tier ConstraintGuardScenario",
        ["MigrationBuilder.AddUniqueConstraint/4"] =
            "named UNIQUE constraint added to an existing table, over one column or a list of columns (both members share one key, the census keys by name and arity) with the ifNotExists guard (ORML-286); the corpus predates it, its text pinned by the Unit tier UniqueConstraintTextTests and UniqueConstraintPostgresUnitTests, its SQLite plan by UniqueConstraintSqlitePlanTests and its behaviour on SQLite and PostgreSQL by the Integration tier UniqueConstraintScenario",
        ["MigrationBuilder.AddCheckConstraint/4"] =
            "named CHECK constraint added to an existing table with the ifNotExists guard (ORML-281); the corpus predates it, its text pinned by the Unit tier CheckConstraintTextTests and CheckConstraintPostgresUnitTests, its SQLite plan by CheckConstraintSqlitePlanTests and its behaviour on SQLite and PostgreSQL by the Integration tier CheckConstraintScenario",
        ["MigrationBuilder.DropCheckConstraint/3"] =
            "drop of a named CHECK constraint, refused for a constraint of another kind (ORML-281); the corpus predates it, its text pinned by the Unit tier CheckConstraintTextTests and CheckConstraintPostgresUnitTests, its SQLite plan by CheckConstraintSqlitePlanTests and its behaviour on SQLite and PostgreSQL by the Integration tier CheckConstraintScenario",
        ["MigrationBuilder.LockTimeout/1"] = "declares how long the migration's unit may wait for a lock; it adds no operation and renders no statement, pinned by Unit/Migrations/MigrationOptionsTests and Integration/Migrations",
        ["MigrationBuilder.StatementTimeout/1"] = "declares how long one statement of the migration's unit may run; it adds no operation and renders no statement, pinned by Unit/Migrations/MigrationOptionsTests and Integration/Migrations",
        ["MigrationBuilder.DropTrigger/3"] = "drops a trigger by table and name; its text on PostgreSQL and its planning on SQLite are pinned by the Unit tier StoredObjects tests and its behaviour on both engines by the Integration tier StoredObjects scenario (ORML-288)",
        ["MigrationBuilder.DropFunction/2"] = "drops a no-argument function by name; its text on PostgreSQL and the StoredFunction refusal on SQLite are pinned by the Unit tier StoredObjects tests and its behaviour by the Integration tier StoredObjects scenario (ORML-288)",
        // ORML-412 S9 (701.1): the method overload took four parameters and shared this entry with the partial index; it takes a
        // first term now (five parameters), so the entry names the partial index only and the method overload has its own.
        ["MigrationBuilder.CreateIndex/4"] =
            "partial index (columns or terms, then IndexCondition values); the corpus predates it, its text on both providers is pinned by the Unit tier PartialIndexBuilderTests and its behaviour on SQLite and PostgreSQL by the Integration tier PartialIndexScenario",
        ["MigrationBuilder.CreateIndex/5"] =
            "index with a method (IndexMethod, a first term, then the rest); the corpus predates it, the method overload's text is pinned by the Unit tier InvertedIndexTests and its behaviour by the Integration tier JsonKeyIndexScenario and PostgresJsonKeyIndexTests",
        ["MigrationBuilder.CreateUniqueIndex/4"] =
            "unique partial index (columns or terms, then IndexCondition values); the corpus predates it, its text on both providers is pinned by the Unit tier PartialIndexBuilderTests and its behaviour on SQLite and PostgreSQL by the Integration tier PartialIndexScenario",
        // ORML-283, standing §701.1 approval: the text of the four comment members is pinned by the goldens of
        // tests/Unit/Neemle.OrmLite.Tests.Unit/Comments and executed by tests/Integration/Neemle.OrmLite.Tests.Integration/Comments.
        ["MigrationBuilder.SetTableComment/2"] = "sets, replaces or removes a table comment as one SetComment node; pinned by Unit/Comments and Integration/Comments",
        ["MigrationBuilder.SetTableComment/3"] = "the same with the prior text supplied for the inverse; pinned by Unit/Comments and Integration/Comments",
        ["MigrationBuilder.SetColumnComment/3"] = "sets, replaces or removes a column comment as one SetComment node; pinned by Unit/Comments and Integration/Comments",
        ["MigrationBuilder.SetColumnComment/4"] = "the same with the prior text supplied for the inverse; pinned by Unit/Comments and Integration/Comments",
        ["TableBuilder.DecimalColumn/6"] = "typed decimal column; the corpus predates typed columns, text pinned by Nodes/DdlOperationTests",
        ["LikePattern.EscapeLiteral/1"] =
            "escape helper beneath every Contains, StartsWith and EndsWith predicate; its text is pinned by LikePatternTests",
        ["LikePattern.Contains/1"] = "wraps EscapeLiteral in the percent signs of a LIKE pattern, pinned by LikePatternTests",
        ["LikePattern.StartsWith/1"] = "appends the percent sign to EscapeLiteral, pinned by LikePatternTests",
        ["LikePattern.EndsWith/1"] = "prepends the percent sign to EscapeLiteral, pinned by LikePatternTests",
        ["DbExtensions.AddParam/3"] =
            "converts a value to the ADO.NET parameter it binds and emits no statement; "
            + "pinned by DbExtensionsAddParamTests",
        ["UpsertSet.ToParam/2"] =
            "data constructor of an upsert term; the term renders no text, "
            + "the upsert text is pinned by the query-upsert entries",
        ["UpsertSet.ToJsonDocumentParam/2"] =
            "data constructor of an upsert term for a JSON document; the term renders no text, "
            + "the upsert text is pinned by the query-upsert entries",
        ["Query.CompileRestore/2"] = "the statement RestoreAsync runs; refused by name (RowHistoryModeException, Disabled) for every [SoftDelete] entity whose row history mode is Off, which is the default, so no restore text is captured; the refusals before that check are pinned by the refusals/restore-* entries",
        ["Query.RestoreAsync/2"] = "refused by name (RowHistoryModeException, Disabled) before any statement for every [SoftDelete] entity whose row history mode is Off, which is the default; the refusals before that check are pinned by the refusals/restore-* entries",
        ["DbActor.EnterUser/1"] = "opens the acting-user scope; the library no longer writes the actor to a connection, so the scope emits no statement and has no transcript",
        ["DbActor.EnterSystem/0"] = "opens the system-actor scope; the library no longer writes the actor to a connection, so the scope emits no statement and has no transcript",
        // ORML-115/124/130, standing §701.1 approval (memory process:roster-test-approval): the text of these members
        // is pinned by the goldens of tests/Unit/Neemle.OrmLite.Tests.Unit and executed by
        // tests/Integration/Neemle.OrmLite.Tests.Integration on SQLite and PostgreSQL.
        ["Query.Over/3"] = "internal factory of the query over a common table expression behind db.Query(cte) and WhereIn(column, cte); its text is pinned by Unit CteRenderingTests",
        ["Query.AsCte/1"] = "names the query's select as a common table expression and emits no statement itself; the WITH text is pinned by Unit CteRenderingTests",
        ["Query.WhereIn/2"] = "WhereIn(column, cte) over the same column; the WITH and IN text is pinned by Unit CteRenderingTests",
        ["Query.ForUpdate/1"] = "ForUpdate(LockWait): NOWAIT and SKIP LOCKED after FOR UPDATE, pinned by Unit LockWaitRenderingTests",
        ["Query.ForNoKeyUpdate/1"] = "ForNoKeyUpdate(LockWait): NOWAIT and SKIP LOCKED after FOR NO KEY UPDATE, pinned by Unit LockWaitRenderingTests",
        ["Query.AncestorsAsync/4"] = "runs CompileAncestors; the WITH RECURSIVE text is pinned by Unit HierarchyRenderingTests",
        ["Query.DescendantsAsync/4"] = "runs CompileDescendants; the WITH RECURSIVE text is pinned by Unit HierarchyRenderingTests",
        ["Query.CompileAncestors/4"] = "the WITH RECURSIVE statement of AncestorsAsync, pinned by Unit HierarchyRenderingTests",
        ["Query.CompileDescendants/4"] = "the WITH RECURSIVE statement of DescendantsAsync, pinned by Unit HierarchyRenderingTests",
        ["OrmContext.ExecuteAsync/2"] = "runs a typed write (a node, or a statement the library compiled) as it is written; the text it sends is the text of the node and is pinned by Unit RunStatementTests, the refusals by RunStatementRefusalTests, and Integration RunStatementTests runs both on SQLite and PostgreSQL (ORML-290)",
        ["OrmContext.ScalarAsync/2"] = "runs a typed read or a write that returns a row and converts its first value; pinned by Unit RunStatementTests and Integration RunStatementTests (ORML-290)",
        ["OrmContext.RowsAsync/3"] = "runs a typed read or a write that returns rows and maps each; pinned by Unit RunStatementTests and Integration RunStatementTests (ORML-290)",
        ["UnitOfWork.ExecuteAsync/2"] = "runs a typed write (a node, or a statement the library compiled) as it is written; the text it sends is the text of the node and is pinned by Unit RunStatementTests, the refusals by RunStatementRefusalTests, and Integration RunStatementTests runs both on SQLite and PostgreSQL (ORML-290)",
        ["UnitOfWork.ScalarAsync/2"] = "runs a typed read or a write that returns a row and converts its first value; pinned by Unit RunStatementTests and Integration RunStatementTests (ORML-290)",
        ["UnitOfWork.RowsAsync/3"] = "runs a typed read or a write that returns rows and maps each; pinned by Unit RunStatementTests and Integration RunStatementTests (ORML-290)",
        ["OrmContext.ReadTableAsync/3"] = "reads every column of the rows of one table named at run time through one lease: the statement is a plain read of the catalogue's columns whose text is pinned by Unit TableReadSqlTests per provider, the refusals by TableReadArgumentTests and TableReadCatalogueTests, and Integration TableReadTypeTests, TableReadQueryTests and TableReadRefusalTests run it on SQLite and PostgreSQL (ORML-291)",
        ["OrmContext.StreamTableAsync/3"] = "the cold stream of the same read, planned from the catalogue at its first advance on the stream's own lease: pinned by Unit TableReadStreamTests and Integration TableReadStreamTests on SQLite and PostgreSQL (ORML-291)",
        ["UnitOfWork.ReadTableAsync/3"] = "the buffered whole-row read inside a unit, on its connection and transaction with no lease taken: pinned by Unit TableReadBufferedTests and Integration TableReadStreamTests on SQLite and PostgreSQL (ORML-291)",
        ["UnitOfWork.StreamTableAsync/3"] = "the whole-row stream inside a unit, borrowing its connection and transaction: pinned by Unit TableReadStreamTests and Integration TableReadStreamTests on SQLite and PostgreSQL (ORML-291)",
        ["OrmContext.NextValueAsync/2"] = "draws one value of a sequence; its text is pinned by Unit NextValueSqlTests (ORML-173)",
        ["OrmContext.NextValuesAsync/3"] = "draws several values of a sequence; its text is pinned by Unit NextValueSqlTests (ORML-173)",
        ["UnitOfWork.NextValueAsync/2"] = "draws one value of a sequence inside a unit; pinned by Unit NextValueSqlTests (ORML-173)",
        ["UnitOfWork.NextValuesAsync/3"] = "draws several values of a sequence inside a unit; pinned by Unit NextValueSqlTests (ORML-173)",
    };

    public static IReadOnlyList<Type> SurveyedTypes => Types.Select(t => t.Type).ToList();

    public static IReadOnlyList<Type> InternalTypes => Types.Where(t => t.Internal).Select(t => t.Type).ToList();

    public static IReadOnlyList<SurfaceMember> Members()
    {
        var members = new List<SurfaceMember>();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var (type, includeInternal) in Types)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var bases = new List<MethodBase>(type.GetMethods(flags));
            bases.AddRange(type.GetConstructors(flags));
            foreach (var method in bases)
            {
                if (method.IsPrivate || method.IsFamily || method.IsFamilyAndAssembly) continue;
                if (method.IsAssembly && !includeInternal && !(type == typeof(Query<>))) continue;
                if (method.GetCustomAttribute<CompilerGeneratedAttribute>() is not null) continue;
                if (method.IsSpecialName && !method.IsConstructor && !IsWantedAccessor(type, method)) continue;
                if (method.Name is "Equals" or "GetHashCode" or "ToString" or "Deconstruct" or "PrintMembers" or "<Clone>$") continue;
                if (method.IsStatic && method.IsConstructor) continue;
                if (method.IsConstructor && !method.IsPublic) continue;
                var key = IlReferences.KeyOf(method);
                if (seen.Add(key)) members.Add(new SurfaceMember(TypeName(type), key));
            }
        }
        return members;
    }

    private static bool IsWantedAccessor(Type type, MethodBase method)
    {
        if (!method.Name.StartsWith("get_", StringComparison.Ordinal)) return false;
        if (type == typeof(Query<>)) return true;
        return method.IsStatic && method.IsPublic;
    }

    public static string TypeName(Type type) =>
        type.Name.Contains('`') ? type.Name[..type.Name.IndexOf('`')] : type.Name;
}
