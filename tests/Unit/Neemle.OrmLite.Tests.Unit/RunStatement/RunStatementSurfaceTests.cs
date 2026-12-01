using System.Data.Common;
using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-290 AC1 and CX4 as fitness tests: the public surface is exactly six members per type and takes no text, every
/// statement a Query compile returns is one the executors run, a Statement's equality leaves the run-stamp out, and the
/// verbatim-text guard can see every child of every node.
/// </summary>
public sealed class RunStatementSurfaceTests
{
    private static readonly string[] Members = ["ExecuteAsync", "ScalarAsync", "RowsAsync"];

    [Theory(DisplayName = "ORML-290 AC1 each of OrmContext and UnitOfWork has exactly the six members with these parameter lists and no string parameter")]
    [InlineData(typeof(OrmContext))]
    [InlineData(typeof(UnitOfWork))]
    public void The_surface_is_six_members_without_text(Type type)
    {
        var found = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => Members.Contains(m.Name)).ToList();

        var signatures = found.Select(Signature).OrderBy(s => s, StringComparer.Ordinal).ToList();
        Assert.Equal(
        [
            "ExecuteAsync(Node, CancellationToken) : Task<Int32>",
            "ExecuteAsync(Statement, CancellationToken) : Task<Int32>",
            "RowsAsync<TRow>(Node, Func<DbDataReader,TRow>, CancellationToken) : Task<List<TRow>>",
            "RowsAsync<TRow>(Statement, Func<DbDataReader,TRow>, CancellationToken) : Task<List<TRow>>",
            "ScalarAsync<T>(Node, CancellationToken) : Task<T>",
            "ScalarAsync<T>(Statement, CancellationToken) : Task<T>",
        ], signatures);
        Assert.All(found, m => Assert.DoesNotContain(m.GetParameters(), p => p.ParameterType == typeof(string)));
        Assert.All(found, m => Assert.True(m.GetParameters()[^1].IsOptional, m.Name + " takes an optional token"));
        Assert.All(found, m => Assert.DoesNotContain(m.GetCustomAttributes(), a => a.GetType().Name == "RequiresCapabilityAttribute"));
    }

    [Fact(DisplayName = "ORML-290 CX4 StatementCompiler.Compile keeps its signature and no other public member of the compiler or of Statement takes text")]
    public void The_compiler_signature_is_unchanged()
    {
        var compile = Assert.Single(typeof(StatementCompiler).GetMethods(BindingFlags.Public | BindingFlags.Static), m => m.Name == "Compile");

        Assert.Equal(
            "Statement Compile(Node, ISqlProvider, StatementKind, String)",
            compile.ReturnType.Name + " Compile(" + string.Join(", ", compile.GetParameters().Select(p => p.ParameterType.Name)) + ")");
        Assert.Equal(
            ["Text", "Parameters", "Kind"],
            typeof(Statement).GetConstructors().Single(c => c.GetParameters().Length == 3).GetParameters().Select(p => p.Name));
    }

    private static string Signature(MethodInfo method)
    {
        var generics = method.IsGenericMethod ? "<" + string.Join(",", method.GetGenericArguments().Select(a => a.Name)) + ">" : "";
        return method.Name + generics + "(" + string.Join(", ", method.GetParameters().Select(p => Name(p.ParameterType))) + ") : " + Name(method.ReturnType);
    }

    private static string Name(Type type) => type.IsGenericType
        ? type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)] + "<" + string.Join(",", type.GetGenericArguments().Select(Name)) + ">"
        : type.Name;

    [Fact(DisplayName = "ORML-290 AC1 a Statement equals one rebuilt from its public parts, and a stamped statement equals an unstamped copy of it")]
    public void Equality_ignores_the_stamp()
    {
        var compiled = StatementCompiler.Compile(StatementTrees.Delete(), PostgresProvider.Instance, StatementKind.Write);
        var rebuilt = new Statement(compiled.Text, compiled.Parameters, compiled.Kind);
        var copy = compiled with { };

        Assert.Equal(compiled, rebuilt);
        Assert.Equal(compiled.GetHashCode(), rebuilt.GetHashCode());
        Assert.Equal(compiled, copy);
        Assert.NotEqual(compiled, compiled with { Text = "x" });
    }

    [Fact(DisplayName = "ORML-290 AC1 the copy a with makes keeps what the statement is, so a copy of a hand-built statement still reads constraint failures as the original did")]
    public void A_copy_keeps_text_parameters_and_kind()
    {
        var compiled = StatementCompiler.Compile(StatementTrees.Update(), PostgresProvider.Instance, StatementKind.Write);

        var copy = compiled with { };

        Assert.Equal(compiled.Text, copy.Text);
        Assert.Same(compiled.Parameters, copy.Parameters);
        Assert.Equal(compiled.Kind, copy.Kind);
    }

    private static readonly string[] Compiles =
    [
        "CompileAggregates", "CompileAncestors", "CompileDelete", "CompileDeleteReturning", "CompileDescendants",
        "CompileInsertMany", "CompileProject", "CompileProjection", "CompilePurge", "CompilePurge", "CompileRestore",
        "CompileScalar", "CompileSelect", "CompileUpdate", "CompileUpdateReturning", "CompileUpsert",
    ];

    [Fact(DisplayName = "ORML-290 AC1 every public Compile member of Query and Grouping is listed here, so a new one cannot be added unrun")]
    public void Every_public_compile_is_covered()
    {
        var found = typeof(Query<>).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Concat(typeof(Grouping<,>).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.Name.StartsWith("Compile", StringComparison.Ordinal) && m.ReturnType == typeof(Statement))
            .Select(m => m.Name).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(Compiles.Append("CompileSelect").Order(StringComparer.Ordinal), found);
    }

    private static IEnumerable<(string Name, Func<OrmContext, Statement> Make)> Library()
    {
        Guid[] ids = [StatementTrees.Id];
        yield return ("CompileSelect", c => StatementItem.Query(c).Where(i => i.Name == "a").CompileSelect());
        yield return ("CompileProjection", c => StatementItem.Query(c).ProjectColumn(i => i.Name).CompileProjection());
        yield return ("CompileProject", c => StatementItem.Query(c).CompileProject([i => i.Name, i => i.Rank]));
        yield return ("CompileScalar", c => StatementItem.Query(c).CompileScalar(i => i.Rank));
        yield return ("CompileAggregates", c => StatementItem.Query(c).AggregateCount().CompileAggregates());
        yield return ("Grouping.CompileSelect", c => StatementItem.Query(c).GroupBy(i => i.Rank).CompileSelect());
        yield return ("CompileAncestors", c => Model.Branches(c).CompileAncestors(b => b.ParentId, 3L));
        yield return ("CompileDescendants", c => Model.Branches(c).CompileDescendants(b => b.ParentId, 3L, includeSelf: true));
        yield return ("CompileDelete", c => StatementItem.Query(c).Where(i => i.Name == "a").CompileDelete());
        yield return ("CompileUpdate", c => StatementItem.Query(c).Where(i => i.Name == "a").Set(i => i.Rank, 1).CompileUpdate());
        yield return ("CompilePurge", c => StatementItem.Query(c).Where(i => i.Name == "a").CompilePurge());
        yield return ("CompilePurge(ids)", c => StatementItem.Query(c).CompilePurge(ids, null));
        yield return ("CompileRestore", c => StatementItem.Query(c).CompileRestore(ids, null));
        yield return ("CompileInsertMany", c => StatementItem.Query(c).CompileInsertMany([new Row<StatementItem>().With(i => i.Id, StatementTrees.Id).With(i => i.Name, "n")]));
        yield return ("CompileUpsert", c => StatementItem.Query(c).CompileUpsert(
            new Row<StatementItem>().With(i => i.Id, StatementTrees.Id).With(i => i.Name, "n"), [i => i.Id], OnConflict.DoNothing));
        yield return ("CompileUpdateReturning", c => StatementItem.Query(c).Where(i => i.Name == "a").Set(i => i.Rank, 1).CompileUpdateReturning([i => i.Id]));
        yield return ("CompileDeleteReturning", c => StatementItem.Query(c).Where(i => i.Name == "a").CompileDeleteReturning([i => i.Id]));
    }

    public static TheoryData<string> LibraryNames
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var (name, _) in Library()) data.Add(name);
            return data;
        }
    }

    [Theory(DisplayName = "ORML-290 AC1 the statement of every Query compile runs on a context and in a unit of work, on both providers' rendering")]
    [MemberData(nameof(LibraryNames))]
    public async Task Every_query_compile_is_runnable(string name)
    {
        var make = Library().Single(l => l.Name == name).Make;
        foreach (var where in new[] { "context", "unit" })
        {
            await using var open = await OpenTarget.OpenAsync(where);
            var statement = make(open.Context);
            var before = open.Store.Commands.Count;

            if (statement.Kind == StatementKind.Write) await open.Target.ExecuteAsync(statement);
            else await open.Target.RowsAsync(statement, _ => 1);

            Assert.Equal(before + 1, open.Store.Commands.Count);
            Assert.Equal(statement.Text, open.Store.Commands[^1].Text);
        }
    }

    [Fact(DisplayName = "ORML-290 AC1 the statements of a SQLite context are runnable there too")]
    public async Task Compiles_of_another_provider_run_there()
    {
        var store = new StatementDatabase();
        await using var context = store.Context(SqliteProvider.Instance);

        foreach (var (_, make) in Library())
        {
            var statement = make(context);
            if (statement.Kind == StatementKind.Write) await context.ExecuteAsync(statement);
            else await context.RowsAsync(statement, _ => 1);
        }

        Assert.Equal(Library().Count(), store.Commands.Count);
    }

    private static readonly Assembly[] NodeAssemblies =
        [typeof(Node).Assembly, typeof(PostgresProvider).Assembly, typeof(SqliteProvider).Assembly, typeof(Sql.SqlWriter).Assembly];

    [Fact(DisplayName = "ORML-290 CX4 Children lists every child slot of every concrete node, so the text guard walks the whole tree")]
    public void Children_lists_every_node_typed_member()
    {
        var types = NodeAssemblies.SelectMany(a => a.GetTypes())
            .Where(t => typeof(Node).IsAssignableFrom(t) && !t.IsAbstract).ToList();
        var problems = new List<string>();

        foreach (var type in types)
        {
            var node = (Node)Make(type, 0);
            var children = node.Children();
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                         .Where(p => p.GetIndexParameters().Length == 0 && p.DeclaringType != typeof(Node)))
            {
                var value = property.GetValue(node);
                var members = value switch
                {
                    Node single => [single],
                    IEnumerable<Node> many => many.ToList(),
                    _ => (IReadOnlyList<Node>)[],
                };
                foreach (var member in members)
                    if (!children.Any(c => ReferenceEquals(c, member)))
                        problems.Add(type.Name + "." + property.Name);
            }
        }

        Assert.True(types.Count > 100, "the scan found " + types.Count + " node types");
        Assert.Empty(problems.Distinct());
    }

    // One instance of a node type with every constructor argument a fresh, distinct value: the walk's own test data.
    private static object Make(Type type, int depth)
    {
        var constructor = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(c => !c.GetParameters().Any(p => p.ParameterType == type))
            .OrderByDescending(c => c.GetParameters().Length).First();
        return constructor.Invoke(constructor.GetParameters().Select(p => Argument(p.ParameterType, depth + 1)).ToArray());
    }

    private static int _fresh;

    private static object? Argument(Type type, int depth)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return "s" + _fresh++;
        if (type == typeof(bool)) return true;
        if (type == typeof(int)) return 1;
        if (type == typeof(long)) return 1L;
        if (type == typeof(object)) return "o";
        if (type.IsEnum) return Enum.GetValues(type).GetValue(0);
        if (type == typeof(NodeList)) return NodeList.Of([new IntLit(_fresh++), new IntLit(_fresh++)]);
        if (type.IsGenericType && type.GetGenericArguments() is [var item] && type.IsAssignableFrom(typeof(List<>).MakeGenericType(item)))
        {
            var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item))!;
            if (item == typeof(string)) list.Add("s" + _fresh++);
            else if (item == typeof(Node)) list.Add(new IntLit(_fresh++));
            return list;
        }
        if (type == typeof(Node) || type.IsAbstract) return new IntLit(_fresh++);
        if (typeof(Node).IsAssignableFrom(type)) return depth > 8 ? new IntLit(_fresh++) : Make(type, depth);
        if (type.IsGenericType) return Activator.CreateInstance(type);
        if (type.IsValueType) return Activator.CreateInstance(type);
        return null;
    }
}
