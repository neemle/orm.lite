#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

    public sealed class MigrationBuilder
    {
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
            return Add(new CreateTable(name, NodeList.Of(t.Columns), t.Constraints.Count == 0 ? null : NodeList.Of(t.Constraints)));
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

        public MigrationBuilder CreateIndex(string name, string table, params string[] columns) =>
            Add(new CreateIndex(name, table, DdlLiterals.Columns(columns)));

        public MigrationBuilder CreateUniqueIndex(string name, string table, params string[] columns) =>
            Add(new CreateIndex(name, table, DdlLiterals.Columns(columns), true));

        public MigrationBuilder CreateIndex(string name, string table, params IndexTerm[] terms) =>
            Add(new CreateIndex(name, table, NodeList.Of(terms.Select(t => t.ToNode()))));

        public MigrationBuilder CreateUniqueIndex(string name, string table, params IndexTerm[] terms) =>
            Add(new CreateIndex(name, table, NodeList.Of(terms.Select(t => t.ToNode())), true));

        public MigrationBuilder DropIndex(string name) => Add(new DropIndex(name));

        /// <summary>
        /// Adds a foreign key over one column, with the database's default action (NO ACTION) on delete and on update.
        /// The same as the member below with both actions left out; it stays so that a migration compiled against an
        /// earlier version still binds to it.
        /// </summary>
        public MigrationBuilder AddForeignKey(string name, string table, string column, string refTable, string refColumn) =>
            AddForeignKey(name, table, column, refTable, refColumn, null, null);

        /// <summary>
        /// Adds a foreign key over one column, with the action the database takes when the referenced row is deleted
        /// (<paramref name="onDelete"/>) or its key is updated (<paramref name="onUpdate"/>). An action left out is not
        /// written, so the database's default (NO ACTION) applies. SET NULL needs a nullable column. Either action may be
        /// given alone; a value that is not a <see cref="ReferentialAction"/> is refused by name before any operation is
        /// added. The derived inverse is <see cref="DropForeignKey"/>.
        /// </summary>
        public MigrationBuilder AddForeignKey(
            string name, string table, string column, string refTable, string refColumn,
            ReferentialAction? onDelete = null, ReferentialAction? onUpdate = null) =>
            AddForeignKey(name, table, new[] { column }, refTable, new[] { refColumn }, onDelete, onUpdate);

        /// <summary>
        /// Adds a foreign key over one or more columns: <paramref name="columns"/> of the table reference
        /// <paramref name="refColumns"/> of <paramref name="refTable"/>, position by position. The lists must be the
        /// same length and not empty, and the referenced columns need a unique or primary key (the database refuses
        /// otherwise when the migration runs). A null list is refused as <see cref="ArgumentNullException"/>, an empty
        /// list or lists of different lengths as <see cref="ArgumentException"/> naming the key, and an action that is
        /// not a <see cref="ReferentialAction"/> as <see cref="ArgumentOutOfRangeException"/>, all before any operation
        /// is added. The derived inverse is <see cref="DropForeignKey"/>.
        /// </summary>
        public MigrationBuilder AddForeignKey(
            string name, string table, IReadOnlyList<string> columns, string refTable, IReadOnlyList<string> refColumns,
            ReferentialAction? onDelete = null, ReferentialAction? onUpdate = null)
        {
            ArgumentNullException.ThrowIfNull(columns);
            ArgumentNullException.ThrowIfNull(refColumns);
            if (columns.Count == 0)
                throw new ArgumentException($"AddForeignKey '{name}' needs at least one column.", nameof(columns));
            if (columns.Count != refColumns.Count)
                throw new ArgumentException(
                    $"AddForeignKey '{name}' has {columns.Count} column(s) and {refColumns.Count} referenced column(s); "
                    + "the two lists must be the same length.",
                    nameof(refColumns));
            CheckAction(name, onDelete, nameof(onDelete));
            CheckAction(name, onUpdate, nameof(onUpdate));
            return Add(new AddForeignKey(
                name, table, DdlLiterals.Columns(columns), refTable, DdlLiterals.Columns(refColumns), onDelete, onUpdate));
        }

        private static void CheckAction(string name, ReferentialAction? action, string parameter)
        {
            if (action is { } value && !Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(
                    parameter, value, $"AddForeignKey '{name}': {(int)value} is not a defined ReferentialAction.");
        }

        public MigrationBuilder DropForeignKey(string name, string table) => Add(new DropForeignKey(name, table));

        public MigrationBuilder InsertData(string table, string[] columns, params object?[][] rows)
        {
            ArgumentNullException.ThrowIfNull(columns);
            ArgumentNullException.ThrowIfNull(rows);
            if (rows.Length == 0) throw new ArgumentException("InsertData needs at least one row.", nameof(rows));
            if (columns.Length == 0)
                throw new ArgumentException("InsertData needs at least one column.", nameof(columns));
            var data = rows.Select(r => (Node)new DataRow(NodeList.Of(r.Select(DdlLiterals.Of))));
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
            return Add(new DeleteData(table, column, NodeList.Of(values.Select(DdlLiterals.Of))));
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
