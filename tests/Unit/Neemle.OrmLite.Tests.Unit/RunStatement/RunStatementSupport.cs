using System.Data.Common;
using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>A row type of the ORML-290 tests: soft-deleted and keyed, so every Query compile of it is available.</summary>
public sealed record StatementItem(Guid Id, string Name, int Rank, DateTime? DeletedAt)
{
    public const string Table = "statement_items";

    static StatementItem() => Register();

    public static void Register() => OrmMeta.Register<StatementItem>(EntityDescriptor.Of(nameof(StatementItem), Table, true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Name", "name", ColumnType.Text, false, false)
        .Property("Rank", "rank", ColumnType.Int32, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "item"));

    public static StatementItem Map(DbDataReader reader) => new(
        reader.GetGuid(0), reader.GetString(1), reader.GetInt32(2), reader.IsDBNull(3) ? null : reader.GetDateTime(3));

    public static Query<StatementItem> Query(OrmContext context)
    {
        Register();
        return new Query<StatementItem>(context, Map);
    }
}

/// <summary>
/// The six members of OrmContext and UnitOfWork behind one shape, so a test is written once and runs on both.
/// </summary>
public interface IStatementTarget
{
    string Name { get; }

    Task<int> ExecuteAsync(Node statement, CancellationToken ct = default);

    Task<int> ExecuteAsync(Statement statement, CancellationToken ct = default);

    Task<T> ScalarAsync<T>(Node statement, CancellationToken ct = default);

    Task<T> ScalarAsync<T>(Statement statement, CancellationToken ct = default);

    Task<List<TRow>> RowsAsync<TRow>(Node statement, Func<DbDataReader, TRow> map, CancellationToken ct = default);

    Task<List<TRow>> RowsAsync<TRow>(Statement statement, Func<DbDataReader, TRow> map, CancellationToken ct = default);
}

public sealed class ContextTarget(OrmContext context) : IStatementTarget
{
    public string Name => "context";

    public Task<int> ExecuteAsync(Node statement, CancellationToken ct = default) => context.ExecuteAsync(statement, ct);

    public Task<int> ExecuteAsync(Statement statement, CancellationToken ct = default) => context.ExecuteAsync(statement, ct);

    public Task<T> ScalarAsync<T>(Node statement, CancellationToken ct = default) => context.ScalarAsync<T>(statement, ct);

    public Task<T> ScalarAsync<T>(Statement statement, CancellationToken ct = default) => context.ScalarAsync<T>(statement, ct);

    public Task<List<TRow>> RowsAsync<TRow>(Node statement, Func<DbDataReader, TRow> map, CancellationToken ct = default) =>
        context.RowsAsync(statement, map, ct);

    public Task<List<TRow>> RowsAsync<TRow>(Statement statement, Func<DbDataReader, TRow> map, CancellationToken ct = default) =>
        context.RowsAsync(statement, map, ct);
}

public sealed class UnitTarget(UnitOfWork unit) : IStatementTarget
{
    public string Name => "unit";

    public Task<int> ExecuteAsync(Node statement, CancellationToken ct = default) => unit.ExecuteAsync(statement, ct);

    public Task<int> ExecuteAsync(Statement statement, CancellationToken ct = default) => unit.ExecuteAsync(statement, ct);

    public Task<T> ScalarAsync<T>(Node statement, CancellationToken ct = default) => unit.ScalarAsync<T>(statement, ct);

    public Task<T> ScalarAsync<T>(Statement statement, CancellationToken ct = default) => unit.ScalarAsync<T>(statement, ct);

    public Task<List<TRow>> RowsAsync<TRow>(Node statement, Func<DbDataReader, TRow> map, CancellationToken ct = default) =>
        unit.RowsAsync(statement, map, ct);

    public Task<List<TRow>> RowsAsync<TRow>(Statement statement, Func<DbDataReader, TRow> map, CancellationToken ct = default) =>
        unit.RowsAsync(statement, map, ct);
}

/// <summary>An open target over a StatementDatabase, disposed with the test.</summary>
public sealed class OpenTarget : IAsyncDisposable
{
    private readonly OrmContext _context;
    private readonly UnitOfWork? _unit;

    private OpenTarget(StatementDatabase store, ISqlProvider provider, UnitOfWork? unit, OrmContext context, IStatementTarget target)
    {
        Store = store;
        Provider = provider;
        _unit = unit;
        _context = context;
        Target = target;
    }

    public StatementDatabase Store { get; }

    public ISqlProvider Provider { get; }

    public IStatementTarget Target { get; }

    public UnitOfWork? Unit => _unit;

    public OrmContext Context => _context;

    public static async Task<OpenTarget> OpenAsync(string where, ISqlProvider? provider = null)
    {
        provider ??= PostgresProvider.Instance;
        var store = new StatementDatabase();
        var context = store.Context(provider);
        if (where == "context") return new OpenTarget(store, provider, null, context, new ContextTarget(context));
        var unit = await UnitOfWork.BeginAsync(context);
        return new OpenTarget(store, provider, unit, context, new UnitTarget(unit));
    }

    public async ValueTask DisposeAsync()
    {
        if (_unit is not null) await _unit.DisposeAsync();
        await _context.DisposeAsync();
    }
}

public static class StatementTrees
{
    public static readonly Guid Id = Guid.Parse("5c1f0000-0000-4000-8000-000000000001");

    private static NodeList Eq(string column, object value) =>
        [new Compare(CompareOp.Equal, new ColumnRef(column), new Param(0, value))];

    public static Node Delete(string name = "gone") => new Delete(new TableRef(StatementItem.Table), new Where(Eq("name", name)));

    public static Node DeleteReturning(string name = "gone") => new Delete(
        new TableRef(StatementItem.Table), new Where(Eq("name", name)), new Returning([new ColumnRef("id")]));

    public static Node Update() => new Update(
        new TableRef(StatementItem.Table), [new Assignment(new ColumnRef("rank"), new Param(1, 7))], new Where(Eq("name", "a")));

    public static Node Select() => new Select(
        [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("rank"), new ColumnRef("deleted_at")],
        new TableRef(StatementItem.Table), new Where(Eq("name", "a")));

    public static Node Count() => new Select(
        [new Call(Fn.Count, [new Star()])], new TableRef(StatementItem.Table));

    public static Node Insert() => new Insert(
        new TableRef(StatementItem.Table),
        [new ColumnRef("id"), new ColumnRef("name")],
        [new ValuesRow([new Param(0, Id), new Param(1, "n")])]);

    public static Node InsertReturning() => new Insert(
        new TableRef(StatementItem.Table),
        [new ColumnRef("id"), new ColumnRef("name")],
        [new ValuesRow([new Param(0, Id), new Param(1, "n")])],
        Returning: new Returning([new ColumnRef("id")]));
}

/// <summary>One instance of any node type, for the tests that walk every node type of an assembly.</summary>
internal static class NodeSamples
{
    // One instance of a node type with every constructor argument a fresh, distinct value: the walk's own test data.
    internal static object Make(Type type, int depth)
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
        if (type == typeof(TableConstraintDef)) return Make(typeof(UniqueDef), depth);
        if (type == typeof(Node) || type.IsAbstract) return new IntLit(_fresh++);
        if (typeof(Node).IsAssignableFrom(type)) return depth > 8 ? new IntLit(_fresh++) : Make(type, depth);
        if (type.IsGenericType) return Activator.CreateInstance(type);
        if (type.IsValueType) return Activator.CreateInstance(type);
        return null;
    }
}
