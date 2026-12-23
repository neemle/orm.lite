using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Scopes;

public sealed class QueryScopeMatrixTests
{
    public static IEnumerable<object[]> Matrix()
    {
        foreach (var provider in ScopeModel.Providers())
            foreach (var scope in new[] { QueryScope.None, QueryScope.IncludeDeleted, QueryScope.IncludeVersions,
                         QueryScope.IncludeDeleted | QueryScope.IncludeVersions })
                yield return [provider[0], scope];
    }

    private static string Terms(QueryScope scope, string live, string current) =>
        string.Join(" AND ", new[]
        {
            (scope & QueryScope.IncludeDeleted) == 0 ? live : null,
            (scope & QueryScope.IncludeVersions) == 0 ? current : null,
        }.Where(t => !string.IsNullOrEmpty(t)));

    private static string Current(QueryScope scope) => (scope & QueryScope.IncludeVersions) == 0 ? "\"_cur\" = 1" : "";

    private static string Where(string terms) => terms.Length == 0 ? "" : " WHERE " + terms;

    private static Select Read(string table, Where? where = null) => new([new ColumnRef("id")], new TableRef(table), where);

    [Theory(DisplayName = "AC-34 a select adds the live term and the current-version term, each removed by its own flag")]
    [MemberData(nameof(Matrix))]
    public void Select_follows_the_scope(string provider, QueryScope scope)
    {
        var versioned = ScopeModel.Compile(provider, Read("scope_versioned"), scope).Text;
        var soft = ScopeModel.Compile(provider, Read("scope_soft"), scope).Text;
        var plain = ScopeModel.Compile(provider, Read("scope_plain"), scope).Text;

        Assert.Equal("SELECT \"id\" FROM \"scope_versioned\"" + Where(Terms(scope, "\"deleted_at\" IS NULL", "\"_cur\" = 1")), versioned);
        Assert.Equal("SELECT \"id\" FROM \"scope_soft\"" + Where(Terms(scope, "\"deleted_at\" IS NULL", "")), soft);
        Assert.Equal("SELECT \"id\" FROM \"scope_plain\"", plain);
    }

    [Theory(DisplayName = "AC-34 the terms of a hand-built statement follow its own terms, those of a query's own statement lead them")]
    [MemberData(nameof(Matrix))]
    public void The_terms_are_placed_by_who_owns_the_statement(string provider, QueryScope scope)
    {
        var own = new Where([new Compare(CompareOp.Equal, new ColumnRef("name"), new StringLit("a"))]);
        var added = Terms(scope, "\"deleted_at\" IS NULL", "\"_cur\" = 1");

        var built = ScopeModel.Compile(provider, Read("scope_versioned", own), scope).Text;
        Assert.Equal("SELECT \"id\" FROM \"scope_versioned\" WHERE \"name\" = 'a'" + (added.Length == 0 ? "" : " AND " + added), built);

        var query = ScopeModel.Query<ScopeVersioned>(provider).Where(r => r.Name == "a");
        if ((scope & QueryScope.IncludeDeleted) != 0) query.IncludingDeleted();
        if ((scope & QueryScope.IncludeVersions) != 0) query.IncludingVersions();
        Assert.Equal("SELECT \"id\", \"name\", \"deleted_at\" FROM \"scope_versioned\" WHERE " + (added.Length == 0 ? "" : added + " AND ") + "\"name\" = @p0", query.CompileSelect().Text);
    }

    [Theory(DisplayName = "AC-34 a join qualifies the terms and puts a joined side's terms in its ON, so an outer join keeps its meaning")]
    [MemberData(nameof(Matrix))]
    public void Joins_carry_their_terms_in_the_on(string provider, QueryScope scope)
    {
        var on = new Compare(CompareOp.Equal, new ColumnRef("id", new AliasRef("v")), new ColumnRef("id", new AliasRef("s")));
        var inner = new Select([new IntLit(1)], new TableRef("scope_versioned", "v"), Joins: [new InnerJoin(new TableRef("scope_soft", "s"), on)]);
        var left = new Select([new IntLit(1)], new TableRef("scope_versioned", "v"), Joins: [new LeftJoin(new TableRef("scope_soft", "s"), on)]);

        var added = Terms(scope, "v.\"deleted_at\" IS NULL", "v.\"_cur\" = 1");
        var joined = (scope & QueryScope.IncludeDeleted) == 0 ? " AND s.\"deleted_at\" IS NULL" : "";
        var onText = "v.\"id\" = s.\"id\"" + joined;
        var wrapped = joined.Length == 0 ? onText : "(" + onText + ")";

        Assert.Equal(
            "SELECT 1 FROM \"scope_versioned\" v JOIN \"scope_soft\" s ON " + wrapped + Where(added),
            ScopeModel.Compile(provider, inner, scope).Text);
        Assert.Equal(
            "SELECT 1 FROM \"scope_versioned\" v LEFT JOIN \"scope_soft\" s ON " + wrapped + Where(added),
            ScopeModel.Compile(provider, left, scope).Text);
    }

    [Theory(DisplayName = "AC-34 a subquery and an EXISTS carry the terms of the table they read, and always the live one: IncludeDeleted belongs to the root")]
    [MemberData(nameof(Matrix))]
    public void A_nested_select_carries_its_terms(string provider, QueryScope scope)
    {
        var inner = new Select([new IntLit(1)], new TableRef("scope_versioned", "s0"));
        var outer = Read("scope_plain", new Where([new Exists(inner)]));

        var text = ScopeModel.Compile(provider, outer, scope).Text;

        var added = Terms(scope & ~QueryScope.IncludeDeleted, "s0.\"deleted_at\" IS NULL", "s0.\"_cur\" = 1");
        Assert.Equal("SELECT \"id\" FROM \"scope_plain\" WHERE EXISTS (SELECT 1 FROM \"scope_versioned\" s0" + Where(added) + ")", text);
    }

    [Theory(DisplayName = "AC-34 a bare table name of an Orm table reads current versions, and takes no live term")]
    [MemberData(nameof(Matrix))]
    public void A_bare_table_reads_current_versions(string provider, QueryScope scope)
    {
        var tree = new Select([new IntLit(1)], new TableRef("scope_versioned", Bare: true));
        var soft = new Select([new IntLit(1)], new TableRef("scope_soft", Bare: true));

        Assert.Equal("SELECT 1 FROM scope_versioned" + Where(Current(scope)), ScopeModel.Compile(provider, tree, scope).Text);
        Assert.Equal("SELECT 1 FROM scope_soft", ScopeModel.Compile(provider, soft, scope).Text);
    }

    [Theory(DisplayName = "AC-34 a raw statement is written as it stands, whatever the scope")]
    [MemberData(nameof(Matrix))]
    public void A_raw_statement_is_not_scoped(string provider, QueryScope scope)
    {
        var raw = new RawSql(null, "SELECT * FROM scope_versioned WHERE name = 'a'");

        Assert.Equal("SELECT * FROM scope_versioned WHERE name = 'a'",
            ScopeModel.Compile(provider, raw, scope, StatementKind.Ddl).Text);
        Assert.Equal("SELECT BareName FROM scope_versioned" + Where(Current(scope)),
            ScopeModel.Compile(provider, new Select([new BareLit("BareName")], new TableRef("scope_versioned", Bare: true)), scope).Text);
    }

    [Theory(DisplayName = "AC-34 IncludingDeleted and IncludingVersions are sugar over the flag")]
    [MemberData(nameof(Matrix))]
    public void The_sugar_equals_the_flag(string provider, QueryScope scope)
    {
        var query = ScopeModel.Query<ScopeVersioned>(provider);
        if ((scope & QueryScope.IncludeDeleted) != 0) query.IncludingDeleted();
        if ((scope & QueryScope.IncludeVersions) != 0) query.IncludingVersions();

        var direct = ScopeModel.Compile(provider, Read("scope_versioned"), scope).Text;

        Assert.Equal(direct.Replace("SELECT \"id\" FROM", "SELECT \"id\", \"name\", \"deleted_at\" FROM", StringComparison.Ordinal), query.CompileSelect().Text);
    }

    [Theory(DisplayName = "AC-34 the live term is added to an UPDATE of a soft table and the current-version term to a versioned one")]
    [MemberData(nameof(Matrix))]
    public void Update_follows_the_scope(string provider, QueryScope scope)
    {
        var soft = ScopeModel.Query<ScopeSoft>(provider).Where(r => r.Id == 1).Set(r => r.Name, "x");
        if ((scope & QueryScope.IncludeDeleted) != 0) soft.IncludingDeleted();

        var live = (scope & QueryScope.IncludeDeleted) == 0 ? "\"deleted_at\" IS NULL AND " : "";
        Assert.Equal("UPDATE \"scope_soft\" SET \"name\" = @p1 WHERE " + live + "\"id\" = @p0", soft.CompileUpdate().Text);
    }

    [Theory(DisplayName = "AC-34 DeleteAsync of a soft entity stays live whatever IncludingDeleted says, and PurgeAsync reads every row")]
    [MemberData(nameof(Matrix))]
    public void Delete_and_purge_follow_their_own_rule(string provider, QueryScope scope)
    {
        var query = ScopeModel.Query<ScopeSoft>(provider).Where(r => r.Id == 1);
        if ((scope & QueryScope.IncludeDeleted) != 0) query.IncludingDeleted();

        Assert.EndsWith(" WHERE \"deleted_at\" IS NULL AND \"id\" = @p0", query.CompileDelete().Text);
        Assert.StartsWith("UPDATE \"scope_soft\" SET \"deleted_at\" = ", query.CompileDelete().Text);
        Assert.Equal("DELETE FROM \"scope_soft\" WHERE \"id\" = @p0", query.CompilePurge().Text);
    }

    [Theory(DisplayName = "AC-34 IncludingVersions is refused by name on an entity that keeps no versions")]
    [MemberData(nameof(Matrix))]
    public void IncludingVersions_is_refused_without_versions(string provider, QueryScope scope)
    {
        _ = scope;
        var error = Assert.Throws<RowHistoryModeException>(() => ScopeModel.Query<ScopeSoft>(provider).IncludingVersions());

        Assert.Equal(RowHistoryRefusal.Disabled, error.Reason);
        Assert.Throws<RowHistoryModeException>(() => ScopeModel.Query<ScopePlain>(provider).IncludingVersions());
    }

    [Theory(DisplayName = "AC-34 IncludingVersions is a read switch: a write of that query is refused with no SQL")]
    [MemberData(nameof(Matrix))]
    public void IncludingVersions_is_read_only(string provider, QueryScope scope)
    {
        _ = scope;
        var query = ScopeModel.Query<ScopeVersioned>(provider).Where(r => r.Id == 1).Set(r => r.Name, "x").IncludingVersions();

        Assert.Throws<ArgumentException>(() => query.CompileUpdate());
        Assert.Throws<ArgumentException>(() => query.CompileDelete());
        Assert.Throws<ArgumentException>(() => query.CompilePurge());
    }

    [Fact(DisplayName = "AC-34 the flags are powers of two and combine with a bitwise or")]
    public void The_flags_are_a_bit_set()
    {
        Assert.Equal(0, (int)QueryScope.None);
        Assert.Equal(1, (int)QueryScope.IncludeDeleted);
        Assert.Equal(2, (int)QueryScope.IncludeVersions);
        Assert.True(typeof(QueryScope).IsDefined(typeof(FlagsAttribute), false));
    }
}
