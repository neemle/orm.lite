using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sql;

public abstract partial class StandardSerializer
{
    private readonly Dictionary<string, int> _namedParameters = new(StringComparer.Ordinal);

    protected void WriteAlterTable(string table) => W.Ddl(DdlKw.Alter).Ddl(DdlKw.Table).Ident(table);

    protected void WriteIfExists() => W.Ddl(DdlKw.If).Kw(Kw.Exists);

    protected void WriteIfNotExists() => W.Ddl(DdlKw.If).Kw(Kw.Not).Kw(Kw.Exists);

    protected virtual void WriteReferentialAction(ReferentialAction action)
    {
        switch (action)
        {
            case ReferentialAction.NoAction:
                W.Kw(Kw.No).Ddl(DdlKw.Action);
                break;
            case ReferentialAction.Restrict:
                W.Ddl(DdlKw.Restrict);
                break;
            case ReferentialAction.Cascade:
                W.Ddl(DdlKw.Cascade);
                break;
            case ReferentialAction.SetNull:
                W.Ddl(DdlKw.Set).Kw(Kw.Null);
                break;
            default:
                throw new NotSupportedException($"{GetType().Name} has no spelling for the referential action {action}.");
        }
    }

    protected void WriteColumnList(IEnumerable<Node> columns)
    {
        W.Open();
        WriteSeparated(columns);
        W.Close();
    }

    protected void WriteAddConstraint(AddForeignKey node)
    {
        W.Ddl(DdlKw.Add);
        WriteForeignKeyClause(node.Constraint, node.Columns, node.ReferencedTable, node.ReferencedColumns, node.OnDelete, node.OnUpdate);
    }

    protected void WriteForeignKeyClause(
        string constraint, NodeList columns, string referencedTable, NodeList referencedColumns, ReferentialAction? onDelete, ReferentialAction? onUpdate)
    {
        W.Ddl(DdlKw.Constraint).Ident(constraint).Ddl(DdlKw.Foreign).Kw(Kw.Key);
        WriteColumnList(columns);
        W.Ddl(DdlKw.References).Ident(referencedTable);
        WriteColumnList(referencedColumns);
        if (onUpdate is { } update)
        {
            W.Ddl(DdlKw.On).Kw(Kw.Update);
            WriteReferentialAction(update);
        }
        if (onDelete is { } delete)
        {
            W.Ddl(DdlKw.On).Ddl(DdlKw.Delete);
            WriteReferentialAction(delete);
        }
    }

    public virtual void Visit(TypeRef node)
    {
        switch (node.Kind)
        {
            case ColumnType.Text:
                W.Atom("text");
                break;
            case ColumnType.Int32:
                W.Atom("integer");
                break;
            case ColumnType.Int64:
                W.Atom("bigint");
                break;
            case ColumnType.Bool:
                W.Atom("boolean");
                break;
            case ColumnType.Double:
                W.Atom("double").Atom("precision");
                break;
            case ColumnType.Date:
                W.Atom("date");
                break;
            case ColumnType.Decimal when node.Precision > 0:
                W.Func("numeric").Int(node.Precision).Comma().Int(node.Scale).Close();
                break;
            case ColumnType.Decimal:
                W.Atom("numeric");
                break;
            default:
                throw new NotSupportedException($"{GetType().Name} has no spelling for the column type {node.Kind}.");
        }
    }

    public virtual void Visit(RawSql node) => W.Atom(node.Text);

    public virtual void Visit(BareLit node) => W.Atom(node.Text);

    public virtual void Visit(NamedParam node)
    {
        if (_inlineParameters)
        {
            Write(ParamLiterals.Of(node.Value));
            return;
        }
        if (!_namedParameters.TryGetValue(node.Parameter, out var ordinal))
        {
            ordinal = _parameters.Count == 0 ? 0 : _parameters.Max(p => p.Ordinal) + 1;
            _namedParameters[node.Parameter] = ordinal;
            _parameters.Add(new StatementParameter(ordinal, node.Parameter, node.Value));
        }
        W.Param(ParameterPrefix, node.Parameter);
    }

    public virtual void Visit(ColumnDef node)
    {
        W.Ident(node.Column);
        Write(node.Type);
        if (!node.Nullable) W.Kw(Kw.Not).Kw(Kw.Null);
        // ORML-120: the SQL standard identity column (PostgreSQL spells it this way).
        if (node.Generated) W.Atom("GENERATED").Kw(Kw.By).Ddl(DdlKw.Default).Kw(Kw.As).Atom("IDENTITY");
        if (node.PrimaryKey) W.Ddl(DdlKw.Primary).Kw(Kw.Key);
        if (node.Default is not null)
        {
            W.Ddl(DdlKw.Default);
            Write(node.Default);
        }
        if (node.Check is not null) Write(node.Check);
    }

    public virtual void Visit(TablePrimaryKey node)
    {
        W.Ddl(DdlKw.Primary).Kw(Kw.Key);
        WriteColumnList(node.Columns);
    }

    public virtual void Visit(ForeignKeyDef node) =>
        WriteForeignKeyClause(node.Constraint, node.Columns, node.ReferencedTable, node.ReferencedColumns, node.OnDelete, node.OnUpdate);

    public virtual void Visit(UniqueDef node)
    {
        W.Ddl(DdlKw.Constraint).Ident(node.Constraint).Ddl(DdlKw.Unique);
        WriteColumnList(node.Columns);
    }

    // ORML-281: CONSTRAINT <name> CHECK (<predicate>), at table level and after a column's other clauses.
    public virtual void Visit(CheckDef node)
    {
        W.Ddl(DdlKw.Constraint).Ident(node.Constraint).Ddl(DdlKw.Check).Open();
        Write(node.Predicate);
        W.Close();
    }

    public virtual void Visit(CreateTable node) => WriteCreateTable(node, strict: false);

    protected void WriteCreateTable(CreateTable node, bool strict)
    {
        W.Ddl(DdlKw.Create).Ddl(DdlKw.Table);
        if (!strict) WriteIfNotExists();
        W.Ident(node.Table);
        W.Open();
        WriteSeparated(node.Columns);
        foreach (var constraint in node.Constraints ?? NodeList.Empty)
        {
            W.Comma();
            Write(constraint);
        }
        W.Close();
    }

    public virtual void Visit(DropTable node)
    {
        W.Ddl(DdlKw.Drop).Ddl(DdlKw.Table);
        WriteIfExists();
        W.Ident(node.Table);
    }

    public virtual void Visit(AddColumn node)
    {
        WriteAlterTable(node.Table);
        W.Ddl(DdlKw.Add).Ddl(DdlKw.Column);
        if (node.IfNotExists) WriteIfNotExists();
        Write(node.Column);
    }

    public virtual void Visit(DropColumn node)
    {
        WriteAlterTable(node.Table);
        W.Ddl(DdlKw.Drop).Ddl(DdlKw.Column);
        if (node.IfExists) WriteIfExists();
        W.Ident(node.Column);
    }

    public virtual void Visit(RenameColumn node)
    {
        WriteAlterTable(node.Table);
        W.Ddl(DdlKw.Rename).Ddl(DdlKw.Column).Ident(node.From).Ddl(DdlKw.To).Ident(node.To);
    }

    public virtual void Visit(RenameTable node)
    {
        WriteAlterTable(node.From);
        W.Ddl(DdlKw.Rename).Ddl(DdlKw.To).Ident(node.To);
    }

    public virtual void Visit(CreateSequence node)
    {
        W.Ddl(DdlKw.Create).Ddl(DdlKw.Sequence);
        if (node.IfNotExists) WriteIfNotExists();
        W.Ident(node.Sequence).Ddl(DdlKw.Start).Ddl(DdlKw.With).Int(node.Start).Ddl(DdlKw.Increment).Kw(Kw.By).Int(node.Increment);
    }

    public virtual void Visit(DropSequence node)
    {
        W.Ddl(DdlKw.Drop).Ddl(DdlKw.Sequence);
        if (node.IfExists) WriteIfExists();
        W.Ident(node.Sequence);
    }

    // ORML-282: one statement, the clauses in the order type, default, nullability; the engine converts the existing
    // default itself for every conversion the rules accept, so no conversion text is ever written.
    public virtual void Visit(AlterColumn node)
    {
        WriteAlterTable(node.Table);
        var first = true;
        void Clause()
        {
            if (!first) W.Comma();
            first = false;
            W.Ddl(DdlKw.Alter).Ddl(DdlKw.Column).Ident(node.Column);
        }

        if (node.To is not null)
        {
            Clause();
            W.Ddl(DdlKw.Set).Atom("DATA").Atom("TYPE");
            Write(node.To);
        }
        if (node.Default is not null)
        {
            Clause();
            W.Ddl(DdlKw.Set).Ddl(DdlKw.Default);
            Write(node.Default);
        }
        else if (node.DropDefault)
        {
            Clause();
            W.Ddl(DdlKw.Drop).Ddl(DdlKw.Default);
        }
        if (node.Nullable is { } nullable)
        {
            Clause();
            W.Ddl(nullable ? DdlKw.Drop : DdlKw.Set).Kw(Kw.Not).Kw(Kw.Null);
        }
    }

    public virtual void Visit(CreateIndex node)
    {
        W.Ddl(DdlKw.Create);
        if (node.Unique) W.Ddl(DdlKw.Unique);
        W.Ddl(DdlKw.Index);
        WriteConcurrencyOption(node);
        WriteIfNotExists();
        W.Ident(node.Index).Ddl(DdlKw.On).Ident(node.Table);
        WriteIndexMethodAndTerms(node);
        if (node.Where is not null) Write(node.Where);
    }

    // The one seam of the index text after the table name: the access method and the terms. The ordered index is the standard
    // text and names no method; a provider that has an inverted index overrides this, one that does not refuses before it
    // renders, and this base never writes an ordered index for an inverted one. It is internal on purpose: a public
    // abstract class must not grow a member that a consumer subclass could hide (CS0114) or must know about, and the
    // provider that overrides it is a friend assembly (the grant is pinned by InternalsGrantTests).
    internal virtual void WriteIndexMethodAndTerms(CreateIndex node)
    {
        if (node.Method.IsInverted)
            throw new NotSupportedException($"{GetType().Name} has no spelling for an inverted index (CreateIndex.Method).");
        WriteColumnList(node.Terms);
    }

    internal virtual void WriteConcurrencyOption(CreateIndex node)
    {
        if (node.Concurrently)
            throw new NotSupportedException(
                $"{GetType().Name} has no spelling for a concurrent build of the index '{node.Index}' on table '{node.Table}' (CreateIndex.Concurrently).");
    }

    public virtual void Visit(DropIndex node)
    {
        W.Ddl(DdlKw.Drop).Ddl(DdlKw.Index);
        if (node.IfExists) WriteIfExists();
        W.Ident(node.Index);
    }

    public virtual void Visit(CreateView node)
    {
        W.Ddl(DdlKw.Create);
        if (node.Replace) W.Kw(Kw.Or).Ddl(DdlKw.Replace);
        if (node.Materialized) W.Ddl(DdlKw.Materialized);
        W.Ddl(DdlKw.View).Ident(node.View).Kw(Kw.As);
        _inlineParameters = true;
        _dataDepth++;
        try
        {
            Write(node.Query);
        }
        finally
        {
            _inlineParameters = false;
            _dataDepth--;
        }
    }

    public virtual void Visit(DropView node)
    {
        W.Ddl(DdlKw.Drop);
        if (node.Materialized) W.Ddl(DdlKw.Materialized);
        W.Ddl(DdlKw.View);
        if (node.IfExists) WriteIfExists();
        W.Ident(node.View);
    }

    public virtual void Visit(AddForeignKey node)
    {
        if (node.IfNotExists)
            throw new NotSupportedException(
                "AddForeignKey with IfNotExists is decided against the live catalogue and has no static statement; run it through MigrationRunner.");
        WriteAlterTable(node.Table);
        WriteAddConstraint(node);
    }

    public virtual void Visit(AddConstraint node)
    {
        if (node.IfNotExists)
            throw new NotSupportedException(
                "AddConstraint with IfNotExists is decided against the live catalogue and has no static statement; run it through MigrationRunner.");
        WriteAlterTable(node.Table);
        W.Ddl(DdlKw.Add);
        Write(node.Definition);
    }

    public virtual void Visit(DropForeignKey node) => WriteDropConstraint(node.Table, node.Constraint, node.IfExists);

    public virtual void Visit(DropConstraint node) => WriteDropConstraint(node.Table, node.Constraint, node.IfExists);

    private void WriteDropConstraint(string table, string constraint, bool ifExists)
    {
        WriteAlterTable(table);
        W.Ddl(DdlKw.Drop).Ddl(DdlKw.Constraint);
        if (ifExists) WriteIfExists();
        W.Ident(constraint);
    }

    public virtual void Visit(DataRow node)
    {
        W.Open();
        WriteSeparated(node.Values);
        W.Close();
    }

    public virtual void Visit(InsertData node)
    {
        TargetsData(node.Table, node.Columns);
        _dataDepth++;
        W.Ddl(DdlKw.Insert).Ddl(DdlKw.Into).Ident(node.Table);
        WriteColumnList(node.Columns);
        W.Ddl(DdlKw.Values);
        if (node.Rows.Count == 0) W.Blank();
        WriteSeparated(node.Rows);
        _dataDepth--;
    }

    // ORML-285: SQLite reads ON CONFLICT directly after a select that has no WHERE as part of a join, so its serializer says
    // true here and the filter below is written; PostgreSQL has no such ambiguity and its text carries no noise.
    protected virtual bool ConflictNeedsFilter => false;

    public virtual void Visit(InsertSelect node)
    {
        TargetsData(node.Table, node.Columns);
        _dataDepth++;
        W.Ddl(DdlKw.Insert).Ddl(DdlKw.Into).Ident(node.Table);
        WriteColumnList(node.Columns);
        Write(node.Conflict is not null && node.Source.Where is null && ConflictNeedsFilter
            ? node.Source with { Where = new Where([new BoolLit(true)]) }
            : node.Source);
        if (node.Conflict is not null) Write(node.Conflict);
        _dataDepth--;
    }

    public virtual void Visit(DeleteData node)
    {
        Changes(node.Table);
        _dataDepth++;
        W.Ddl(DdlKw.Delete).Kw(Kw.From).Ident(node.Table).Kw(Kw.Where).Ident(node.Column).Kw(Kw.In).Open();
        WriteSeparated(node.Values);
        W.Close();
        _dataDepth--;
    }

    public virtual void Visit(UpdateData node)
    {
        Changes(node.Table);
        _dataDepth++;
        W.Kw(Kw.Update).Ident(node.Table).Kw(Kw.Set);
        WriteSeparated(node.Assignments);
        W.Kw(Kw.Where);
        Write(node.Where);
        _dataDepth--;
    }

    public virtual void Visit(DeleteDataWhere node)
    {
        Changes(node.Table);
        _dataDepth++;
        W.Ddl(DdlKw.Delete).Kw(Kw.From).Ident(node.Table).Kw(Kw.Where);
        Write(node.Where);
        _dataDepth--;
    }

    public virtual void Visit(SessionLock node) =>
        throw new NotSupportedException($"{GetType().Name} has no spelling for a session lock.");

    public virtual void Visit(ConvertForeignKeyAction node) => throw MustBeLowered(node);

    public virtual void Visit(ConvertToLiveOnlyIndex node) => throw MustBeLowered(node);

    public virtual void Visit(SoftDeleteColumn node) => throw MustBeLowered(node);

    public virtual void Visit(SetComment node) => throw MustBeLowered(node);

    public virtual void Visit(Script node) => throw MustBeLowered(node);

    public virtual void Visit(ReconcileIndex node) => throw MustBeLowered(node);

    public virtual void Visit(ReconcileIndexes node) => throw MustBeLowered(node);

    private NotSupportedException MustBeLowered(Node node) =>
        new NotSupportedException($"{node.Name} reaches {GetType().Name} only after the provider has lowered it; compile it with DdlCompiler.");
}
