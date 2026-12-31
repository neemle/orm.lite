#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

    public sealed partial class MigrationBuilder
    {
        private static readonly Func<object?, Node> LiteralOf = DdlLiterals.Of;

        private readonly List<Node> _ops = new List<Node>();
        private readonly ISqlProvider _provider;

        public MigrationBuilder(ISqlProvider provider)
        {
            ArgumentNullException.ThrowIfNull(provider);
            _provider = provider;
        }

        internal MigrationBuilder Scratch() => new(_provider);

        public IReadOnlyList<Node> Nodes => _ops;

        /// <summary>What this migration asks of the unit that applies it; empty unless it declared a timeout.</summary>
        public MigrationOptions Options { get; internal set; } = MigrationOptions.None;

        /// <summary>
        /// How long the unit of this migration may wait for a lock. The runner applies it to this migration's unit only;
        /// a wait over the limit fails the unit and rolls it back. Zero, negative and unrepresentable values are refused.
        /// A second call replaces the first.
        /// </summary>
        public MigrationBuilder LockTimeout(TimeSpan timeout)
        {
            Options = Options with { LockTimeout = MigrationOptions.Check(nameof(LockTimeout), timeout) };
            return this;
        }

        /// <summary>
        /// How long any one statement of the unit of this migration may run. The runner applies it to this migration's
        /// unit only; a statement over the limit fails the unit and rolls it back. Zero, negative and unrepresentable
        /// values are refused. A second call replaces the first.
        /// </summary>
        public MigrationBuilder StatementTimeout(TimeSpan timeout)
        {
            Options = Options with { StatementTimeout = MigrationOptions.Check(nameof(StatementTimeout), timeout) };
            return this;
        }

        public IReadOnlyList<string> Render(ISqlProvider provider) => DdlCompiler.Render(_ops, provider);

        public MigrationBuilder Add(Node op)
        {
            ArgumentNullException.ThrowIfNull(op);
            _ops.Add(op);
            return this;
        }

        /// <summary>
        /// The one escape hatch for a statement the builder has no method for. The text is written for the provider
        /// named by <paramref name="providerId"/>, is refused when it is rendered for any other provider, and has no
        /// derived inverse, so a migration that holds it declares its own Down or is Irreversible. The caller owns
        /// the statement's dialect and safety; the library does not check it.
        /// </summary>
        public MigrationBuilder Raw(string providerId, string sql) => Add(new RawSql(providerId, sql));

        public MigrationBuilder CreateTable(string name, Action<TableBuilder> build)
        {
            var t = new TableBuilder(_provider);
            build(t);
            TableRules.RequireValidKeys(name, t, nameof(build));
            TableRules.RequireCheckColumns(name, t, nameof(build));
            var node = new CreateTable(name, NodeList.Of(t.Columns), t.Constraints.Count == 0 ? null : NodeList.Of(t.Constraints));
            TableRules.RequireDistinctConstraintNames(node, nameof(build));
            return Add(node);
        }

        public MigrationBuilder DropTable(string name) => Add(new DropTable(name));

        public MigrationBuilder AddColumn(string table, string name, ColumnType type, bool nullable = true, Node? defaultValue = null) =>
            Add(new AddColumn(table, new ColumnDef(name, new TypeRef(type), nullable, false, defaultValue)));

        public MigrationBuilder AddDecimalColumn(string table, string name, int precision, int scale, bool nullable = true, Node? defaultValue = null) =>
            Add(new AddColumn(table, new ColumnDef(name, new TypeRef(ColumnType.Decimal, precision, scale), nullable, false, defaultValue)));

        public MigrationBuilder AddJsonbColumn(string table, string name, bool nullable = true) =>
            AddColumn(table, name, ColumnType.Json, nullable, nullable ? null : Defaults.EmptyDocument);

        public MigrationBuilder DropColumn(string table, string name) => Add(new DropColumn(table, name));

        public MigrationBuilder RenameColumn(string table, string from, string to) => Add(new RenameColumn(table, from, to));

        public MigrationBuilder RenameTable(string from, string to) => Add(new RenameTable(from, to));

        /// <summary>
        /// Changes the type, the default and the nullability of one column in one operation. The type change states the
        /// current and the new type and is limited to conversions both providers perform to one stored value (see
        /// docs/migrations.md); the unit fails when the live column is not the stated type. PostgreSQL runs one native
        /// statement; SQLite rebuilds the table. The operation has no derived inverse: the migration declares its own
        /// Down or is Irreversible.
        /// </summary>
        public MigrationBuilder AlterColumn(string table, string column, Action<ColumnAlteration> change)
        {
            ArgumentNullException.ThrowIfNull(table);
            ArgumentNullException.ThrowIfNull(column);
            ArgumentNullException.ThrowIfNull(change);
            var alteration = new ColumnAlteration();
            change(alteration);
            if (!alteration.HasChange)
                throw new ArgumentException($"the change of column '{column}' of table '{table}' records no change.", nameof(change));
            return Add(alteration.ToNode(table, column));
        }

        public MigrationBuilder CreateIndex(string name, string table, params string[] columns) =>
            Add(new CreateIndex(name, table, DdlLiterals.Columns(Needed(name, columns, nameof(columns)))));

        public MigrationBuilder CreateUniqueIndex(string name, string table, params string[] columns) =>
            Add(new CreateIndex(name, table, DdlLiterals.Columns(Needed(name, columns, nameof(columns))), true));

        public MigrationBuilder CreateIndex(string name, string table, params IndexTerm[] terms) =>
            Add(new CreateIndex(name, table, NodeList.Of(Needed(name, terms, nameof(terms)).Select(t => t.ToNode()))));

        public MigrationBuilder CreateUniqueIndex(string name, string table, params IndexTerm[] terms) =>
            Add(new CreateIndex(name, table, NodeList.Of(Needed(name, terms, nameof(terms)).Select(t => t.ToNode())), true));

        // An index has at least one term (a column or an expression). The eight overloads that take an array cannot say so in
        // their signature without breaking a compiled caller, so the call is refused here, by the name of the index and of the
        // argument, before any node is made; a null array is the caller's mistake of another kind. The node refuses the same
        // shape again when it is built by hand (CreateIndex.Refusal).
        private static T[] Needed<T>(string name, T[]? items, string parameter)
        {
            ArgumentNullException.ThrowIfNull(items, parameter);
            if (items.Length == 0)
                throw new ArgumentException($"The index '{name}' needs at least one term.", parameter);
            return items;
        }

        // The four filtered overloads below sit behind OverloadResolutionPriority(-1) so that a call the earlier
        // overloads can bind (two untyped nulls after the table name, for one) keeps binding to them; a call that
        // passes conditions fits only these four and binds as before.

        /// <summary>
        /// A partial index: only the rows that match every one of <paramref name="filter"/> are indexed. The
        /// conditions are AND-combined and written as the index's WHERE; their values are typed literals. Every
        /// condition must name a column, use a defined operator and, when it compares with text, carry text that is
        /// valid SQL text (no NUL, no lone surrogate), and a filter holds at least one condition;
        /// otherwise the call is refused with an <see cref="ArgumentException"/> that names the index and the
        /// position of the condition. A provider without the PartialIndex capability refuses the unit when it is
        /// rendered, and the build refuses the call (ORMLITE016) when OrmLiteProviders names such a provider.
        /// </summary>
        [OverloadResolutionPriority(-1)]
        public MigrationBuilder CreateIndex(string name, string table, string[] columns, params IndexCondition[] filter)
        {
            return Add(new CreateIndex(name, table, DdlLiterals.Columns(Needed(name, columns, nameof(columns))), false, FilterOf(name, filter)));
        }

        /// <summary>A unique partial index: a duplicate key is refused only among the rows that match <paramref name="filter"/>.</summary>
        [OverloadResolutionPriority(-1)]
        public MigrationBuilder CreateUniqueIndex(string name, string table, string[] columns, params IndexCondition[] filter)
        {
            return Add(new CreateIndex(name, table, DdlLiterals.Columns(Needed(name, columns, nameof(columns))), true, FilterOf(name, filter)));
        }

        /// <inheritdoc cref="CreateIndex(string, string, string[], IndexCondition[])"/>
        [OverloadResolutionPriority(-1)]
        public MigrationBuilder CreateIndex(string name, string table, IndexTerm[] terms, params IndexCondition[] filter)
        {
            return Add(new CreateIndex(name, table, NodeList.Of(Needed(name, terms, nameof(terms)).Select(t => t.ToNode())), false, FilterOf(name, filter)));
        }

        /// <inheritdoc cref="CreateUniqueIndex(string, string, string[], IndexCondition[])"/>
        [OverloadResolutionPriority(-1)]
        public MigrationBuilder CreateUniqueIndex(string name, string table, IndexTerm[] terms, params IndexCondition[] filter)
        {
            return Add(new CreateIndex(name, table, NodeList.Of(Needed(name, terms, nameof(terms)).Select(t => t.ToNode())), true, FilterOf(name, filter)));
        }

        /// <summary>
        /// An index organised by <paramref name="method"/>: <see cref="IndexMethod.Inverted"/> for containment and text
        /// search (a provider without the InvertedIndex capability refuses the unit by name, and the build refuses the
        /// call, ORMLITE016, when OrmLiteProviders names such a provider), the b-tree for <see cref="IndexMethod.BTree"/>.
        /// A consumer built at C# 12 or lower must not pass the literal <c>default</c> as the method with an index term
        /// after it (CS0121); typed <c>default(IndexMethod)</c> and <see cref="IndexMethod.BTree"/> bind everywhere.
        /// The index has at least one term: <paramref name="first"/> is required and <paramref name="rest"/> carries the others,
        /// so a call with no term does not compile. There is no unique form: an inverted index cannot be unique.
        /// </summary>
        [OverloadResolutionPriority(-1)]
        public MigrationBuilder CreateIndex(string name, string table, IndexMethod method, IndexTerm first, params IndexTerm[] rest)
        {
            ArgumentNullException.ThrowIfNull(rest);
            var index = new CreateIndex(
                name, table, NodeList.Of(rest.Prepend(first).Select((t, i) => TermNode(name, i, t)))) { Method = method };
            if (index.Refusal() is { } reason)
                throw new ArgumentException($"The index '{name}' {reason}", nameof(method));
            return Add(index);
        }

        private static Node TermNode(string name, int position, IndexTerm term)
        {
            if (term.Column is null)
                throw new ArgumentException(
                    $"Term {position + 1} of the index '{name}' is a default IndexTerm and names no column.", position == 0 ? "first" : "rest");
            try
            {
                return term.ToNode();
            }
            catch (ArgumentException refused)
            {
                throw new ArgumentException($"Term {position + 1} of the index '{name}': {refused.Message}", position == 0 ? "first" : "rest", refused);
            }
        }

        private static Where FilterOf(string name, IndexCondition[] filter)
        {
            ArgumentNullException.ThrowIfNull(filter);
            if (filter.Length == 0)
                throw new ArgumentException(
                    $"The partial index '{name}' needs at least one condition; use the overload without a filter for a full index.",
                    nameof(filter));
            for (var i = 0; i < filter.Length; i++)
            {
                if (string.IsNullOrEmpty(filter[i].Column))
                    throw new ArgumentException(
                        $"Condition {i + 1} of the partial index '{name}' names no column (a default IndexCondition, or a null or empty column).",
                        nameof(filter));
                if (!Enum.IsDefined(filter[i].Op))
                    throw new ArgumentException(
                        $"Condition {i + 1} of the partial index '{name}' uses the undefined operator {(int)filter[i].Op}.",
                        nameof(filter));
                if (filter[i].Op is not (IndexFilterOp.IsNull or IndexFilterOp.NotNull)
                    && filter[i].Value is string text && TextDefects.Of(text) is { } defect)
                    throw new ArgumentException(
                        $"Condition {i + 1} of the partial index '{name}' compares with text that holds {defect}; remove it from the value.",
                        nameof(filter));
            }
            return new Where(NodeList.Of(filter.Select(c => c.ToNode())));
        }

        public MigrationBuilder DropIndex(string name) => Add(new DropIndex(name));

        /// <summary>
        /// Creates a sequence (PostgreSQL). With <paramref name="ifNotExists"/> (the default) the unit reads the
        /// catalogue: no relation of that name, and it creates the sequence and marks it with this migration's version;
        /// a sequence, and it does nothing; any other relation, and it is refused by name and kind. The derived Down
        /// drops the sequence only when it carries this migration's marker, and leaves any other. With <c>false</c> an
        /// existing relation of the name fails and the derived Down is the plain drop.
        /// </summary>
        public MigrationBuilder CreateSequence(string name, long start = 1, long increment = 1, bool ifNotExists = true)
        {
            ArgumentOutOfRangeException.ThrowIfZero(increment);
            return Add(new CreateSequence(name, start, increment, ifNotExists));
        }

        public MigrationBuilder DropSequence(string name, bool ifExists = true) => Add(new DropSequence(name, ifExists));

        /// <summary>
        /// Adds a foreign key over one column, with the database's default action (NO ACTION) on delete and on update.
        /// The same as <see cref="AddForeignKeyWithActions"/> with both actions left out; it is the member of the
        /// published package and the only member of its name, so that a migration compiled against an earlier version
        /// still binds to it and a method group of it keeps its natural delegate type. A null argument is refused as
        /// <see cref="ArgumentNullException"/> naming the parameter, before any operation is added.
        /// </summary>
        public MigrationBuilder AddForeignKey(string name, string table, string column, string refTable, string refColumn) =>
            AddForeignKeyWithActions(name, table, column, refTable, refColumn, null, null);

        /// <summary>
        /// Adds a foreign key over one column, with the action the database takes when the referenced row is deleted
        /// (<paramref name="onDelete"/>) or its key is updated (<paramref name="onUpdate"/>). An action left out is not
        /// written, so the database's default (NO ACTION) applies. SET NULL is meant for a nullable column; the database
        /// does not check that when the key is added, and deleting a parent row fails later over a NOT NULL column. Either
        /// action may be given alone; a value that is not a <see cref="ReferentialAction"/> is refused by name before any
        /// operation is added. With <paramref name="ifNotExists"/> the key is added only when the table holds no constraint of
        /// that name, of any kind: the migration planner reads the catalogue and the match is the name alone, so an equal
        /// definition under another name adds a second key and the same name with another definition adds nothing. The
        /// guarded form has no static statement and no derived inverse (whether it added the key is decided when it runs, and a
        /// rollback must not drop a key the migration did not create), so a migration that holds it writes its own Down.
        /// A null name, table, column, referenced table or referenced column is refused as
        /// <see cref="ArgumentNullException"/> naming the parameter, before any operation is added. The name is not
        /// <c>AddForeignKey</c>, which stays the five-string member of the published package alone.
        /// </summary>
        public MigrationBuilder AddForeignKeyWithActions(
            string name, string table, string column, string refTable, string refColumn,
            ReferentialAction? onDelete = null, ReferentialAction? onUpdate = null, bool ifNotExists = false)
        {
            ArgumentNullException.ThrowIfNull(column);
            ArgumentNullException.ThrowIfNull(refColumn);
            return AddKey(
                nameof(AddForeignKeyWithActions),
                name, table, new[] { column }, refTable, new[] { refColumn }, onDelete, onUpdate, ifNotExists);
        }

        /// <summary>
        /// Adds a foreign key over one or more columns: <paramref name="columns"/> of the table reference
        /// <paramref name="refColumns"/> of <paramref name="refTable"/>, position by position. The lists must be the
        /// same length and not empty, and the referenced columns need a unique or primary key (the database refuses
        /// otherwise when the migration runs). A null list is refused as <see cref="ArgumentNullException"/>, an empty
        /// list or lists of different lengths as <see cref="ArgumentException"/> naming the key, a null element of either list as
        /// <see cref="ArgumentNullException"/> naming the key and the position, and an action that is
        /// not a <see cref="ReferentialAction"/> as <see cref="ArgumentOutOfRangeException"/>, all before any operation
        /// is added. <paramref name="ifNotExists"/> is the guard of <see cref="AddForeignKeyWithActions"/>. The derived
        /// inverse of the unguarded add is <see cref="DropForeignKey(string, string)"/>; the guarded add has none.
        /// </summary>
        public MigrationBuilder AddCompositeForeignKey(
            string name, string table, IReadOnlyList<string> columns, string refTable, IReadOnlyList<string> refColumns,
            ReferentialAction? onDelete = null, ReferentialAction? onUpdate = null, bool ifNotExists = false)
        {
            ArgumentNullException.ThrowIfNull(columns);
            ArgumentNullException.ThrowIfNull(refColumns);
            columns = [.. columns];
            refColumns = [.. refColumns];
            if (columns.Count == 0)
                throw new ArgumentException(
                    $"{nameof(AddCompositeForeignKey)} '{name}' needs at least one column.", nameof(columns));
            if (columns.Count != refColumns.Count)
                throw new ArgumentException(
                    $"{nameof(AddCompositeForeignKey)} '{name}' has {columns.Count} column(s) and "
                    + $"{refColumns.Count} referenced column(s); "
                    + "the two lists must be the same length.",
                    nameof(refColumns));
            RequireNames(nameof(AddCompositeForeignKey), name, columns, nameof(columns));
            RequireNames(nameof(AddCompositeForeignKey), name, refColumns, nameof(refColumns));
            return AddKey(
                nameof(AddCompositeForeignKey), name, table, columns, refTable, refColumns, onDelete, onUpdate,
                ifNotExists);
        }

        private MigrationBuilder AddKey(
            string member, string name, string table, IReadOnlyList<string> columns, string refTable,
            IReadOnlyList<string> refColumns,
            ReferentialAction? onDelete, ReferentialAction? onUpdate, bool ifNotExists)
        {
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(table);
            ArgumentNullException.ThrowIfNull(refTable);
            CheckAction(member, name, onDelete, nameof(onDelete));
            CheckAction(member, name, onUpdate, nameof(onUpdate));
            return Add(new AddForeignKey(
                name, table, DdlLiterals.Columns(columns), refTable, DdlLiterals.Columns(refColumns), onDelete, onUpdate)
            {
                IfNotExists = ifNotExists,
            });
        }

        private static void RequireNames(string member, string name, IReadOnlyList<string> names, string parameter)
        {
            for (var i = 0; i < names.Count; i++)
                if (names[i] is null)
                    throw new ArgumentNullException(
                        parameter, $"{member} '{name}': element {i + 1} of the list is null.");
        }

        private static void CheckAction(string member, string name, ReferentialAction? action, string parameter)
        {
            if (action is { } value && !Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(
                    parameter, value, $"{member} '{name}': {(int)value} is not a defined ReferentialAction.");
        }

        /// <summary>
        /// Drops a foreign key of a table: the statement fails when the table has no foreign key of that name. A constraint of
        /// another kind that carries the name is refused by name on both providers, with a pointer to
        /// <see cref="DropConstraint"/>, which drops any kind, table first. This is the member of the published package
        /// and the only member of its name, so its method group has the natural delegate type and a lookup by name
        /// alone finds one method; the form that states the absent case is <see cref="DropForeignKeyGuarded"/>.
        /// </summary>
        public MigrationBuilder DropForeignKey(string name, string table) => Add(new DropForeignKey(name, table));

        /// <summary>
        /// As <see cref="DropForeignKey"/>, with the absent case stated: with <paramref name="ifExists"/>
        /// a table that has no constraint of that name is left as it is, without it the provider's error surfaces unchanged;
        /// a constraint of another kind is refused either way (the member reads the catalogue for both values, which is
        /// why it is named for the guard and not for the flag). A table that does not exist is an error either way. A
        /// drop has no derived inverse. It drops foreign keys only and takes the name first;
        /// <see cref="DropConstraint"/> drops a constraint of any kind and takes the table first.
        /// </summary>
        public MigrationBuilder DropForeignKeyGuarded(string name, string table, bool ifExists) =>
            Add(new DropForeignKey(name, table) { IfExists = ifExists });

        /// <summary>
        /// Drops the constraint named <paramref name="name"/> of <paramref name="table"/>, whatever its kind (primary key,
        /// foreign key, unique or check), as <see cref="DropForeignKeyGuarded"/> does for a foreign key. The
        /// table comes first. SQLite sees only constraints written with a name (at the table level or inline on a column), so
        /// a primary key the library wrote itself and an unnamed constraint are not droppable by name there. A constraint of a
        /// table the library keeps for itself is refused by name. A drop has no derived inverse.
        /// </summary>
        public MigrationBuilder DropConstraint(string table, string name, bool ifExists) =>
            Add(new DropConstraint(table, name, ifExists));

        /// <summary>
        /// Adds the named constraint <c>UNIQUE (columns)</c> to an existing table; the table comes first, as it does for
        /// <see cref="DropConstraint"/>. PostgreSQL adds it natively and builds the backing index under the table lock, so a long
        /// table wants the migration timeouts; SQLite adds it by rebuilding the table (rows are copied and their rowids
        /// reassigned, indexes, triggers, views and foreign keys are put back). Existing rows that repeat the tuple fail the
        /// migration with an error and nothing is changed (the engine's own for the rows and the column; on SQLite the library's own, naming the table, for a name that is already taken and for a table that does not exist); a name that any constraint of the table already
        /// carries (of any kind), a column the table does not have and a table that does not exist fail the same way. On PostgreSQL
        /// the name is also the name of a relation of the schema (the backing index), and a clash with another relation is the
        /// server's error. With <paramref name="ifNotExists"/> nothing is added when the table already holds a constraint of that
        /// name, of any kind: the match is the name alone, so an equal definition under another name adds a second constraint and
        /// the same name with another definition adds nothing. The guarded form has no static statement and no derived inverse
        /// (a rollback must not drop a constraint the migration did not create). The derived inverse of the plain add drops the
        /// constraint only while the name still carries a unique constraint. A null list is refused as
        /// <see cref="ArgumentNullException"/>, an empty list, a blank, repeated or null-holding column as
        /// <see cref="ArgumentException"/> (<see cref="ArgumentNullException"/> for null), all before any operation is added. A
        /// constraint of a table the library keeps for itself is refused by name.
        /// </summary>
        public MigrationBuilder AddUniqueConstraint(string table, string name, IReadOnlyList<string> columns, bool ifNotExists = false)
        {
            ConstraintNames.RequireTable(table, nameof(AddUniqueConstraint));
            ConstraintNames.Require(name, nameof(name), nameof(AddUniqueConstraint));
            var copy = ConstraintNames.RequireColumns(columns, nameof(columns), nameof(AddUniqueConstraint));
            return Add(new AddConstraint(table, new UniqueDef(name, DdlLiterals.Columns(copy))) { IfNotExists = ifNotExists });
        }

        /// <summary>As the member over a list of columns, for one column.</summary>
        public MigrationBuilder AddUniqueConstraint(string table, string name, string column, bool ifNotExists = false) =>
            AddUniqueConstraint(table, name, [column], ifNotExists);

        /// <summary>
        /// Adds the named constraint <c>CHECK (predicate)</c> to an existing table; the table comes first, as it does for
        /// <see cref="DropConstraint"/>. PostgreSQL adds it natively and validates every existing row under the table lock (the
        /// migration timeouts apply to a long table); SQLite cannot alter a CHECK in place, so it adds it by rebuilding the table
        /// (rows are copied and their rowids reassigned, indexes, triggers, views and every earlier constraint are put back), and
        /// the copy is the validation. Existing rows that violate the predicate (a NULL result passes), a name that any constraint of
        /// the table already carries (of any kind), a column the table does not have and a table that does not exist fail the
        /// migration with an error and nothing is changed (the engine's own for the rows and the column; on SQLite the library's own, naming the table, for a name that is already taken and for a table that does not exist). With <paramref name="ifNotExists"/> nothing is added when
        /// the table already holds a constraint of that name, of any kind: the match is the name alone. The guarded form has no
        /// static statement and no derived inverse; the derived inverse of the plain add drops the constraint only while the name
        /// still carries a check. A null table, name or predicate, a blank name and a predicate that reads the clock
        /// (<see cref="ColumnValue.Now"/>) or generates a value (<see cref="ColumnValue.NewUuid"/>) are refused before any operation is added; a check on a table the library keeps for itself
        /// is refused by name.
        /// </summary>
        public MigrationBuilder AddCheckConstraint(string table, string name, ColumnPredicate predicate, bool ifNotExists = false)
        {
            ConstraintNames.RequireTable(table, nameof(AddCheckConstraint));
            return Add(new AddConstraint(table, CheckRules.Definition(name, predicate, nameof(AddCheckConstraint))) { IfNotExists = ifNotExists });
        }

        /// <summary>
        /// Drops the CHECK constraint named <paramref name="name"/> of <paramref name="table"/>, and only a check: a unique,
        /// foreign key, primary key or other constraint that carries the name is refused by name, before any change, pointing at
        /// <see cref="DropConstraint(string, string, bool)"/>, with or without <paramref name="ifExists"/>. With
        /// <paramref name="ifExists"/> a table that holds no constraint of the name is left alone; without it an absent name is the
        /// database's error and nothing is changed. SQLite removes a table-level check, or cuts an inline column check and keeps the
        /// column's other clauses, by rebuilding the table; only a named check is found by name there. The drop has no derived
        /// inverse (it is lossy: the library does not keep the predicate); a migration that drops one writes its own Down with
        /// <see cref="AddCheckConstraint"/>. A check of a table the library keeps for itself is refused by name.
        /// </summary>
        public MigrationBuilder DropCheckConstraint(string table, string name, bool ifExists = false)
        {
            ConstraintNames.RequireTable(table, nameof(DropCheckConstraint));
            ConstraintNames.Require(name, nameof(name), nameof(DropCheckConstraint));
            return Add(new DropConstraint(table, name, ifExists) { OnlyKind = CatalogConstraintKind.Check });
        }

        public MigrationBuilder InsertData(string table, string[] columns, params object?[][] rows)
        {
            ArgumentNullException.ThrowIfNull(columns);
            ArgumentNullException.ThrowIfNull(rows);
            if (rows.Length == 0) throw new ArgumentException("InsertData needs at least one row.", nameof(rows));
            if (columns.Length == 0)
                throw new ArgumentException("InsertData needs at least one column.", nameof(columns));
            var data = rows.Select(r => (Node)new DataRow(NodeList.Of(r.Select(LiteralOf))));
            return Add(new InsertData(table, DdlLiterals.Columns(columns), NodeList.Of(data)));
        }

        public MigrationBuilder InsertData<T>(EntityDescriptor entity, Func<T, object?[]> values, params T[] rows)
        {
            ArgumentNullException.ThrowIfNull(entity);
            ArgumentNullException.ThrowIfNull(values);
            ArgumentNullException.ThrowIfNull(rows);
            return InsertData(entity.Table, entity.ColumnNames.ToArray(), rows.Select(r => values(r).Select(ParamLiterals.Normalise).ToArray()).ToArray());
        }

        public MigrationBuilder DeleteData(string table, string column, params object?[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            if (values.Length == 0) throw new ArgumentException("DeleteData needs at least one value to match.", nameof(values));
            if (values.Any(v => v is null))
                throw new ArgumentException(
                    "DeleteData cannot match a null value: an IN list never matches NULL, "
                    + "so the delete would silently skip it.",
                    nameof(values));
            return Add(new DeleteData(table, column, NodeList.Of(values.Select(LiteralOf))));
        }

        public Query<T> From<T>() => ViewDefinitions.Source<T>(_provider);

        public MigrationBuilder CreateView(ViewDefinition view) =>
            Add(new CreateView(view.View, view.Query) { Materialized = view.Materialized });

        public MigrationBuilder ReplaceView(ViewDefinition view) =>
            Add(new CreateView(view.View, view.Query, true) { Materialized = view.Materialized });

        public MigrationBuilder DropView(string name) => Add(new DropView(name));

        public MigrationBuilder CreateViews(params ViewDefinition[] views)
        {
            foreach (var view in ViewDefinitions.InDependencyOrder(views)) CreateView(view);
            return this;
        }

        public MigrationBuilder DropViews(params ViewDefinition[] views)
        {
            foreach (var view in ViewDefinitions.InDependencyOrder(views).Reverse())
                Add(new DropView(view.View) { Materialized = view.Materialized });
            return this;
        }
    }
