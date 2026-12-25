using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sql;

public abstract partial class StandardSerializer : INodeVisitor, ISerializer, IScopedSerializer
{
    private readonly List<StatementParameter> _parameters = new();

    private IScopeSource? _scope;

    private QueryScope _effective;

    private int _selectDepth;

    private int _nesting;

    private TableRef? _insertInto;

    private TableRef? _conflictInto;

    private TableRef? _placed;

    private int _dataDepth;

    private static readonly string QuotientDigits = "1." + new string('0', 48);

    internal virtual bool FoldsNames => false;

    private bool Folds(TableRef table) => FoldsNames || table.Bare;

    private void Place(TableRef table)
    {
        _placed = table;
        Write(table);
    }

    private void Project(NodeList columns, TableRef? source)
    {
        if (source is not null) _scope?.Project(source, Folds(source), columns);
    }

    private static TableRef? Joined(Node join) => join switch
    {
        InnerJoin inner => inner.Table,
        LeftJoin left => left.Table,
        _ => null,
    };

    private void WriteSource(TableRef table)
    {
        if (_dataDepth > 0) _scope?.Read(table, Folds(table));
        Place(table);
    }

    private protected void Changes(TableRef table) => _scope?.Change(table, Folds(table));

    private protected void Changes(string table) => Changes(new TableRef(table));

    private protected void Stray(TableRef table)
    {
        if (_scope is { AsStored: false }) Changes(table);
        else if (_dataDepth > 0) _scope?.Read(table, Folds(table));
    }

    private protected string Captured(Action write)
    {
        var outer = W;
        var parameters = _parameters.ToArray();
        var named = new Dictionary<string, int>(_namedParameters, _namedParameters.Comparer);
        W = new SqlWriter(IdentifierLimit);
        try
        {
            write();
            return W.ToString();
        }
        finally
        {
            W = outer;
            _parameters.Clear();
            _parameters.AddRange(parameters);
            _namedParameters.Clear();
            foreach (var (name, ordinal) in named) _namedParameters.Add(name, ordinal);
        }
    }

    private protected string CapturedBlock(Action write)
    {
        _dataDepth++;
        try
        {
            return Captured(write);
        }
        finally
        {
            _dataDepth--;
        }
    }

    private void TargetsData(string table, NodeList columns)
    {
        _conflictInto = new TableRef(table);
        if (NamesVersionColumn(columns)) Changes(_conflictInto);
    }

    private static bool NamesVersionColumn(NodeList columns) =>
        columns.Any(c => c is not ColumnRef column || VersionColumns.Contains(column.Column));

    private static readonly IReadOnlySet<string> VersionColumns =
        new HashSet<string>(["_ver", "_cur", "_at", "_actor", "_tx"], StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<Node> Slots(Node? node) => node is null ? [] : [node];

    private bool _inlineParameters;

    // The offset of the CommonTable being written: its parameters move onto the slots its reader reserved for them.
    private int _parameterShift;

    internal virtual (string Provider, int Bytes)? IdentifierLimit => null;

    private SqlWriter? _writer;

    protected SqlWriter W
    {
        get => _writer ??= new SqlWriter(IdentifierLimit);
        private set => _writer = value;
    }

    public SerializedStatement Serialize(Node root)
    {
        _scope ??= NoScope.Instance;
        root.Accept(this);
        return new SerializedStatement(W.ToString(), _parameters.ToList());
    }

    SerializedStatement IScopedSerializer.Serialize(Node root, IScopeSource scope)
    {
        _scope = scope;
        _effective = scope.Base;
        return Serialize(root);
    }

    private IReadOnlyList<Node> ScopeTermsOf(TableRef? table, bool qualify)
    {
        if (_scope is null || table is null) return [];
        Node? qualifier = table.Alias is not null ? new AliasRef(table.Alias) : qualify ? new TableRef(table.Table, null, table.Bare) : null;
        return _scope.Terms(table, qualifier, _effective, Folds(table));
    }

    private void WriteScopedWhere(Where? where, IReadOnlyList<Node> added, bool root)
    {
        if (added.Count == 0)
        {
            if (where is not null) Write(where);
            return;
        }
        W.Kw(Kw.Where);
        var leads = root && _scope!.Lead;
        WriteConjunction(where is null ? added : leads ? [.. added, .. where.Terms] : [.. where.Terms, .. added]);
    }

    private void WriteScopedOn(Node on, TableRef table, QueryScope? own)
    {
        var enclosing = _effective;
        _effective = own ?? enclosing;
        var added = ScopeTermsOf(table, true);
        _effective = enclosing;
        Write(added.Aggregate(on, (left, right) => new And(left, right)));
    }

    public string Fragment(Node node)
    {
        node.Accept(this);
        return W.ToString();
    }

    protected virtual string ParameterPrefix => "@";

    // A parameter written inside a CommonTable is named by the slot its reader reserved for it.
    protected virtual string ParameterName(int ordinal) =>
        "p" + (ordinal + _parameterShift).ToString(System.Globalization.CultureInfo.InvariantCulture);

    protected virtual string FunctionName(Fn function) => function switch
    {
        Fn.Count => "count",
        Fn.Sum => "sum",
        Fn.Min => "min",
        Fn.Lower => "lower",
        Fn.Coalesce => "coalesce",
        Fn.Max => "max",
        Fn.Length => "length",
        _ => throw new NotSupportedException($"no spelling for {function}."),
    };

    protected virtual string OperatorOf(CompareOp op) => op switch
    {
        CompareOp.Equal => "=",
        CompareOp.NotEqual => "<>",
        CompareOp.Less => "<",
        CompareOp.LessOrEqual => "<=",
        CompareOp.Greater => ">",
        CompareOp.GreaterOrEqual => ">=",
        _ => throw new NotSupportedException($"no spelling for {op}."),
    };

    protected void Write(Node node) => node.Accept(this);

    protected void WriteSeparated(IEnumerable<Node> nodes)
    {
        var first = true;
        foreach (var node in nodes)
        {
            if (!first) W.Comma();
            first = false;
            Write(node);
        }
    }

    protected void WriteConjunction(IEnumerable<Node> nodes)
    {
        var first = true;
        foreach (var node in nodes)
        {
            if (!first) W.Kw(Kw.And);
            first = false;
            Write(node);
        }
    }

    protected virtual void WriteCastType(CastType type)
    {
        switch (type)
        {
            case CastType.Text:
                W.Atom("text");
                break;
            case CastType.Boolean:
                W.Atom("boolean");
                break;
            case CastType.Double:
                W.Atom("double").Atom("precision");
                break;
            case CastType.Decimal:
                W.Atom("numeric");
                break;
            case CastType.Uuid:
                W.Atom("uuid");
                break;
            default:
                throw new NotSupportedException($"{GetType().Name} has no spelling for a cast to {type}.");
        }
    }

    public virtual void Visit(Star node)
    {
        if (node.Qualifier is null)
        {
            W.Atom("*");
            return;
        }
        if (IsPlainName(node.Qualifier)) W.BareName(node.Qualifier);
        else W.Ident(node.Qualifier);
        W.Dot().Atom("*");
    }

    // A lowercase letter, digit or underscore name (not starting with a digit) reads the same bare or quoted on every
    // provider, and a bare alias such as o is written that way in the FROM clause; any other name would change, or break
    // the statement, if written bare, so it is quoted like a table name.
    private static bool IsPlainName(string name)
    {
        if (name.Length == 0 || char.IsAsciiDigit(name[0])) return false;
        foreach (var c in name)
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_')) return false;
        return true;
    }

    public virtual void Visit(NullLit node) => W.Kw(Kw.Null);

    public virtual void Visit(ClockNow node) => W.Kw(Kw.CurrentTimestamp);

    // ORML-285: a provider that has a spelling for a generated uuid overrides this; the capability check stops every other
    // before a statement is built, so reaching it is a provider that declared the capability and wrote no spelling. Virtual,
    // not abstract, so a serializer built on this one needs no change (the SessionLock precedent).
    public virtual void Visit(NewUuid node) =>
        throw new NotSupportedException($"{GetType().Name} has no spelling for a generated uuid.");

    public virtual void Visit(BoolLit node) => W.Atom(node.Value ? "true" : "false");

    public virtual void Visit(IntLit node) => W.Int(node.Value);

    // The invariant text of a decimal holds digits, a sign and a point only (never an exponent or a group separator).
    public virtual void Visit(DecimalLit node) => W.Atom(node.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public virtual void Visit(StringLit node) => WriteTextLiteral(node.Value);

    // A string literal that holds caller text: every writer of one goes through here. A provider whose literal needs
    // more than the doubled quote writes it differently (PostgreSQL: an escape string when the text holds a backslash).
    protected virtual void WriteTextLiteral(string value) => W.Str(value);

    public virtual void Visit(AliasRef node) => W.BareName(node.Alias);

    public virtual void Visit(TableRef node)
    {
        if (!ReferenceEquals(node, _placed)) Stray(node);
        _placed = null;
        if (node.Bare) W.BareName(node.Table);
        else W.Ident(node.Table);
        if (node.Alias is not null) W.BareName(node.Alias);
    }

    public virtual void Visit(Param node)
    {
        if (_inlineParameters)
        {
            Write(ParamLiterals.Of(node.Value));
            return;
        }
        var name = node.Alias ?? ParameterName(node.Ordinal);
        W.Param(ParameterPrefix, name);
        _parameters.Add(new StatementParameter(node.Ordinal + _parameterShift, name, node.Value));
    }

    public virtual void Visit(RowLock node)
    {
        if (node.Strength == RowLockStrength.Share)
        {
            W.Kw(Kw.For).Atom("SHARE");
            return;
        }
        if (node.Strength != RowLockStrength.Update)
            throw new NotSupportedException($"{GetType().Name} has no spelling for a {node.Strength} row lock.");
        W.Kw(Kw.For).Kw(Kw.Update);
    }

    // NOWAIT or SKIP LOCKED after the lock of any strength; nothing for the default wait.
    private void WriteLockWait(LockWait wait)
    {
        if (wait == LockWait.NoWait) W.Atom("NOWAIT");
        else if (wait == LockWait.SkipLocked) W.Atom("SKIP").Atom("LOCKED");
    }

    public virtual void Visit(With node)
    {
        W.Atom("WITH");
        if (node.Recursive) W.Atom("RECURSIVE");
        WriteSeparated(node.Tables);
    }

    public virtual void Visit(CommonTable node)
    {
        W.Ident(node.Table).Kw(Kw.As).Open();
        _parameterShift += node.ParameterOffset;
        Write(node.Query);
        _parameterShift -= node.ParameterOffset;
        W.Close();
    }

    public virtual void Visit(UnionAll node)
    {
        Write(node.Left);
        W.Atom("UNION").Atom("ALL");
        Write(node.Right);
    }

    public virtual void Visit(ColumnRef node)
    {
        if (node.Owner is not null)
        {
            if (node.Owner is TableRef owner) Place(owner);
            else Write(node.Owner);
            W.Dot();
        }
        if (node.Bare) W.BareName(node.Column);
        else W.Ident(node.Column);
    }

    public virtual void Visit(And node)
    {
        W.Open();
        Write(node.Left);
        W.Kw(Kw.And);
        Write(node.Right);
        W.Close();
    }

    public virtual void Visit(Or node)
    {
        W.Open();
        Write(node.Left);
        W.Kw(Kw.Or);
        Write(node.Right);
        W.Close();
    }

    public virtual void Visit(Not node)
    {
        W.Kw(Kw.Not).Open();
        Write(node.Operand);
        W.Close();
    }

    public virtual void Visit(Group node)
    {
        W.Open();
        Write(node.Inner);
        W.Close();
    }

    public virtual void Visit(Compare node)
    {
        Write(node.Left);
        W.Atom(OperatorOf(node.Op));
        Write(node.Right);
    }

    public virtual void Visit(IsNull node)
    {
        Write(node.Operand);
        W.Kw(Kw.Is).Kw(Kw.Null);
    }

    public virtual void Visit(IsNotNull node)
    {
        Write(node.Operand);
        W.Kw(Kw.Is).Kw(Kw.Not).Kw(Kw.Null);
    }

    public virtual void Visit(InList node)
    {
        Write(node.Operand);
        W.Kw(Kw.In).Open();
        WriteSeparated(node.Items);
        W.Close();
    }

    public virtual void Visit(InSubquery node)
    {
        Write(node.Operand);
        W.Kw(Kw.In).Open();
        Write(node.Query);
        W.Close();
    }

    public virtual void Visit(Like node)
    {
        Write(node.Operand);
        W.Kw(Kw.Like);
        Write(node.Pattern);
        WriteEscapeClause(node.Escape);
    }

    // ESCAPE 'c'.
    protected void WriteEscapeClause(char escape)
    {
        W.Kw(Kw.Escape);
        WriteTextLiteral(escape.ToString());
    }

    public abstract void Visit(ILike node);

    public virtual void Visit(Exists node)
    {
        if (node.Negated) W.Kw(Kw.Not);
        W.Kw(Kw.Exists).Open();
        Write(node.Query);
        W.Close();
    }

    public virtual void Visit(ScalarSubquery node)
    {
        W.Open();
        Write(node.Query);
        W.Close();
    }

    public virtual void Visit(Call node)
    {
        W.Func(FunctionName(node.Function));
        WriteSeparated(node.Arguments);
        W.Close();
    }

    public virtual void Visit(Aggregate node)
    {
        switch (node.Function)
        {
            case AggregateFn.CountDistinct:
                W.Func(FunctionName(Fn.Count)).Kw(Kw.Distinct);
                Write(node.Operand);
                W.Close();
                break;
            case AggregateFn.SumOrZero:
            case AggregateFn.DecimalSumOrZero:
                W.KwCall(Kw.Coalesce).KwCall(Kw.Sum).KwCall(Kw.Coalesce);
                Write(node.Operand);
                W.Comma().Int(0).Close().Close().Comma().Int(0).Close();
                break;
            case AggregateFn.Min:
            case AggregateFn.DecimalMin:
                W.Func(FunctionName(Fn.Min));
                Write(node.Operand);
                W.Close();
                break;
            case AggregateFn.Max:
            case AggregateFn.DecimalMax:
                W.Func(FunctionName(Fn.Max));
                Write(node.Operand);
                W.Close();
                break;
            case AggregateFn.DecimalAvg:
                W.Func("round").Func("sum");
                Write(node.Operand);
                W.Close().Atom("*").Atom(QuotientDigits).Atom("/").Func("count");
                Write(node.Operand);
                W.Close().Comma().Int(node.Scale).Close();
                break;
            case AggregateFn.Avg:
                W.Func("avg");
                Write(node.Operand);
                W.Close();
                break;
            default:
                throw new NotSupportedException($"no spelling for {node.Function}.");
        }
    }

    public virtual void Visit(CountFiltered node)
    {
        W.Func(FunctionName(Fn.Count)).Atom("*").Close();
        W.Kw(Kw.Filter).Open().Kw(Kw.Where);
        Write(node.Filter);
        W.Close();
    }

    public virtual void Visit(Cast node)
    {
        W.KwCall(Kw.Cast);
        Write(node.Operand);
        W.Kw(Kw.As);
        WriteCastType(node.Type);
        W.Close();
    }

    public virtual void Visit(CaseWhen node)
    {
        W.Kw(Kw.Case).Kw(Kw.When);
        Write(node.Condition);
        W.Kw(Kw.Then);
        Write(node.Result);
        if (node.Otherwise is not null)
        {
            W.Kw(Kw.Else);
            Write(node.Otherwise);
        }
        W.Kw(Kw.End);
    }

    public virtual void Visit(Aliased node)
    {
        Write(node.Operand);
        W.Kw(Kw.As).Ident(node.Alias);
    }

    public abstract void Visit(AnyOf node);

    public virtual void Visit(NullSafeEquals node)
    {
        Write(node.Left);
        W.Kw(Kw.Is).Kw(Kw.Not).Kw(Kw.Distinct).Kw(Kw.From);
        Write(node.Right);
    }

    public abstract void Visit(Comparable node);

    public abstract void Visit(JsonKeyText node);

    public abstract void Visit(JsonKeyExists node);

    public abstract void Visit(JsonArrayContainsString node);

    public abstract void Visit(JsonArrayContainsAny node);

    public abstract void Visit(OptionRank node);

    public abstract void Visit(MovedNumberOrEpochMillis node);

    // ORML-389: virtual, not abstract, like the other members INodeVisitor gained after 0.1.0 (NewUuid above), so a
    // serializer written against 0.1.0 still loads; a provider that reads a custom field overrides both, and the
    // refusal names the node.
    public virtual void Visit(CustomFieldRead node) => throw INodeVisitor.Unsupported(this, node);

    public virtual void Visit(CustomFieldOperand node) => throw INodeVisitor.Unsupported(this, node);

    public virtual void Visit(OrderTerm node)
    {
        Write(node.Operand);
        if (node.Collation is not null) W.Ddl(DdlKw.Collate).Ident(node.Collation);
        W.Kw(node.Descending ? Kw.Desc : Kw.Asc);
        if (node.Nulls != NullsPlacement.Unspecified)
            W.Kw(Kw.Nulls).Kw(node.Nulls == NullsPlacement.First ? Kw.First : Kw.Last);
    }

    public virtual void Visit(OrderBy node)
    {
        W.Kw(Kw.Order).Kw(Kw.By);
        WriteSeparated(node.Terms);
    }

    public virtual void Visit(Where node)
    {
        W.Kw(Kw.Where);
        WriteConjunction(node.Terms);
    }

    public virtual void Visit(Limit node) => W.Kw(Kw.Limit).Int(node.Count);

    public virtual void Visit(Offset node) => W.Kw(Kw.Offset).Int(node.Count);

    public virtual void Visit(Select node)
    {
        var enclosing = _effective;
        var root = _nesting == 0;
        var deeper = node.Rows == WriteRows.None ? 1 : 0;
        _effective = node.Scope ?? (_selectDepth == 0 ? enclosing : enclosing & ~QueryScope.IncludeDeleted);
        _selectDepth += deeper;
        _nesting++;
        try
        {
            WriteSelect(node, root);
        }
        finally
        {
            _selectDepth -= deeper;
            _nesting--;
            _effective = enclosing;
        }
    }

    private void WriteSelect(Select node, bool root)
    {
        if (node.With is not null) Write(node.With);
        W.Kw(Kw.Select);
        if (node.Distinct) W.Kw(Kw.Distinct);
        WriteSeparated(node.Columns);
        if (node.From is not null)
        {
            W.Kw(Kw.From);
            WriteSource(node.From);
        }
        if (node.Joins is not null)
            foreach (var join in node.Joins) Write(join);
        if (node.Rows == WriteRows.None)
        {
            Project(node.Columns, node.From);
            foreach (var join in node.Joins ?? NodeList.Empty) Project(node.Columns, Joined(join));
        }
        var own = node.Rows == WriteRows.Stored ? [] : ScopeTermsOf(node.From, node.Joins is { Count: > 0 });
        WriteScopedWhere(node.Where, own, root);
        if (node.GroupBy is { Count: > 0 })
        {
            W.Kw(Kw.Group).Kw(Kw.By);
            WriteSeparated(node.GroupBy);
        }
        if (node.Having is not null)
        {
            W.Kw(Kw.Having);
            Write(node.Having);
        }
        if (node.OrderBy is not null) Write(node.OrderBy);
        WritePaging(node.Limit, node.Offset);
        if (node.Lock is not null)
        {
            Write(node.Lock);
            WriteLockWait(node.Lock.Wait);
        }
    }

    protected virtual void WritePaging(Limit? limit, Offset? offset)
    {
        if (limit is not null) Write(limit);
        if (offset is not null) Write(offset);
    }

    public virtual void Visit(InnerJoin node)
    {
        W.Kw(Kw.Join);
        WriteSource(node.Table);
        W.Kw(Kw.On);
        WriteScopedOn(node.On, node.Table, node.Scope);
    }

    public virtual void Visit(Assignment node)
    {
        Write(node.Target);
        W.Atom("=");
        Write(node.Value);
    }

    public virtual void Visit(ValuesRow node)
    {
        W.Open();
        WriteSeparated(node.Values);
        W.Close();
    }

    public virtual void Visit(Returning node)
    {
        W.Kw(Kw.Returning);
        WriteSeparated(node.Columns);
    }

    public virtual void Visit(ConflictUpdate node)
    {
        if (_conflictInto is not null) Changes(_conflictInto);
        W.Kw(Kw.Do).Kw(Kw.Update).Kw(Kw.Set);
        WriteSeparated(node.Assignments);
        var added = ScopeTermsOf(_insertInto, true);
        if (node.Where is null && added.Count == 0) return;
        W.Kw(Kw.Where);
        WriteConjunction(node.Where is null ? added : [.. added, node.Where]);
    }

    public virtual void Visit(Conflict node)
    {
        W.Kw(Kw.On).Kw(Kw.Conflict);
        if (node.Target.Count > 0)
        {
            W.Open();
            WriteSeparated(node.Target);
            W.Close();
        }
        var live = node.LiveTarget && _insertInto is { Bare: false } into ? _scope?.LiveTerm(into, null) : null;
        if (node.TargetWhere is not null || live is not null)
        {
            W.Kw(Kw.Where);
            WriteConjunction([.. Slots(live), .. Slots(node.TargetWhere)]);
        }
        if (node.Update is null) W.Kw(Kw.Do).Kw(Kw.Nothing);
        else Write(node.Update);
    }

    public virtual void Visit(Insert node)
    {
        W.Kw(Kw.Insert).Kw(Kw.Into);
        _insertInto = node.Into;
        _conflictInto = node.Into;
        if (NamesVersionColumn(node.Columns)) Changes(node.Into);
        _dataDepth++;
        Place(node.Into);
        if (node.Columns.Count == 0)
            DefaultValues(node);
        else
        {
            W.Open();
            WriteSeparated(node.Columns);
            W.Close();
            W.Kw(Kw.Values);
            WriteSeparated(node.Rows);
        }
        if (node.Conflict is not null) Write(node.Conflict);
        if (node.Returning is not null)
        {
            Project(node.Returning.Columns, node.Into);
            Write(node.Returning);
        }
        _dataDepth--;
    }

    // ORML-266 (P3R2-F3): an insert that names no column takes every column's default. "()" VALUES "()" is a syntax
    // error on both engines; DEFAULT VALUES is the standard form both accept, and it inserts exactly ONE row, so an
    // insert of several such rows is refused rather than silently inserting one. SQLite does not accept ON CONFLICT
    // after DEFAULT VALUES, so an upsert of such a row is refused on every engine alike, before any SQL runs.
    private void DefaultValues(Insert node)
    {
        if (node.Rows.Count != 1 || node.Conflict is not null)
            throw new InvalidOperationException(
                "an insert that names no column takes every column's default (DEFAULT VALUES), which is one row per "
                + "statement and has no ON CONFLICT clause; this insert has " + node.Rows.Count + " row(s)"
                + (node.Conflict is null ? "" : " and an ON CONFLICT clause") + ", so it is refused before any SQL.");
        W.Ddl(DdlKw.Default).Kw(Kw.Values);
    }

    public virtual void Visit(Update node)
    {
        var root = _nesting++ == 0;
        W.Kw(Kw.Update);
        Changes(node.Table);
        _dataDepth++;
        Place(node.Table);
        W.Kw(Kw.Set);
        WriteSeparated(node.Assignments);
        WriteScopedWhere(node.Where, ScopeTermsOf(node.Table, false), root);
        if (node.Returning is not null) Write(node.Returning);
        _dataDepth--;
        _nesting--;
    }

    public virtual void Visit(Delete node)
    {
        var root = _nesting++ == 0;
        W.Kw(Kw.Delete).Kw(Kw.From);
        Changes(node.From);
        _dataDepth++;
        Place(node.From);
        WriteScopedWhere(node.Where, ScopeTermsOf(node.From, false), root);
        if (node.Returning is not null) Write(node.Returning);
        _dataDepth--;
        _nesting--;
    }

    public virtual void Visit(Plus node)
    {
        Write(node.Left);
        W.Atom("+");
        Write(node.Right);
    }

    public virtual void Visit(Coalesce node)
    {
        W.KwCall(Kw.Coalesce);
        Write(node.Value);
        W.Comma();
        Write(node.Fallback);
        W.Close();
    }

    public abstract void Visit(ClockPlusMinutes node);

    public abstract void Visit(NamedLock node);

    public abstract void Visit(JsonDocumentOrEmpty node);

    public abstract void Visit(JsonConcat node);

    public abstract void Visit(JsonRemoveKey node);

    public abstract void Visit(JsonObjectOf node);

    public abstract void Visit(JsonIntOrZero node);
}
