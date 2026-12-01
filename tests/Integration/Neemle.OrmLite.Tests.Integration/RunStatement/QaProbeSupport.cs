using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// QA SCRATCH (not part of the item, never committed): shared helpers of the QA probes.
internal static class Q
{
    public static readonly string LogPath = Environment.GetEnvironmentVariable("QA_LOG")
        ?? (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is { } ws ? Path.Combine(ws, "TestResults", "qa-probe.log") : Path.Combine(Path.GetTempPath(), "qa-probe.log"));

    private static readonly object Gate = new();

    public static void Log(string line)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, line + "\n");
        }
    }

    public static readonly string[] Payloads =
    [
        "x; DROP TABLE rs_items; --",
        "\"; DROP TABLE rs_items; --",
        "'; DROP TABLE rs_items; --",
        "x\"); CREATE TABLE rs_made (i integer); --",
        "x'); CREATE TABLE rs_made (i integer); --",
        "a\u0000b; CREATE TABLE rs_made (i integer)",
        "a\nb; CREATE TABLE rs_made (i integer);\n--",
        "$$; CREATE TABLE rs_made (i integer); $$",
        "\\",
        "\\'; CREATE TABLE rs_made (i integer); --",
        "id) FROM rs_items; CREATE TABLE rs_made (i integer); SELECT (1",
        "/*", "*/", "--", "",
    ];

    public static string Describe(Exception e) => e.GetType().Name + ": " + (e.Message.Length > 140 ? e.Message[..140] : e.Message).Replace("\n", " ");

    public static async Task<(string Outcome, Exception? Error)> TryAsync(Func<Task> call)
    {
        try
        {
            await call();
            return ("RAN", null);
        }
        catch (ArgumentException e) { return ("REFUSED " + Describe(e), e); }
        catch (CapabilityNotSupportedException e) { return ("CAPABILITY " + Describe(e), e); }
        catch (ConstraintViolationException e) { return ("CONSTRAINT " + e.Kind, e); }
        catch (OperationCanceledException e) { return ("CANCELLED " + e.GetType().Name, e); }
        catch (InvalidOperationException e) { return ("INVALIDOP " + Describe(e), e); }
        catch (System.Data.Common.DbException e) { return ("DBERR " + Describe(e), e); }
        catch (NotSupportedException e) { return ("NOTSUPPORTED " + Describe(e), e); }
        catch (Exception e) { return ("OTHER " + Describe(e), e); }
    }

    public static IEnumerable<Type> NodeTypes(Assembly assembly) =>
        assembly.GetTypes().Where(t => typeof(Node).IsAssignableFrom(t) && !t.IsAbstract && t.IsPublic);

    public static IReadOnlySet<Type> DataNodes() =>
        (IReadOnlySet<Type>)typeof(Node).Assembly.GetType("Neemle.OrmLite.StatementShape")!
            .GetField("DataNodes", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    public static IReadOnlySet<Type> NotDataNodes() =>
        (IReadOnlySet<Type>)typeof(Node).Assembly.GetType("Neemle.OrmLite.StatementShape")!
            .GetField("NotDataNodes", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    // Builds an instance of a concrete node type with distinct sentinel children for every Node-typed constructor parameter.
    private static int _counter;

    public static object? Make(Type type, int depth = 0)
    {
        if (type == typeof(string)) return "s" + Interlocked.Increment(ref _counter);
        if (type == typeof(bool)) return false;
        if (type == typeof(char)) return 'x';
        if (type == typeof(int)) return 1;
        if (type == typeof(long)) return 1L;
        if (type == typeof(object)) return "v";
        var under = Nullable.GetUnderlyingType(type);
        if (under is not null) return Make(under, depth);
        if (type.IsEnum) return Enum.GetValues(type).GetValue(0);
        if (type == typeof(NodeList)) return NodeList.Create([(Node)Make(typeof(Node), depth + 1)!, (Node)Make(typeof(Node), depth + 1)!]);
        if (type == typeof(Node)) return new Param(Interlocked.Increment(ref _counter), "p");
        if (type == typeof(Select)) return new Select([new ColumnRef("c" + Interlocked.Increment(ref _counter))], new TableRef("t" + _counter));
        if (typeof(Node).IsAssignableFrom(type))
        {
            var concrete = type.IsAbstract ? null : type;
            if (concrete is null) return new Param(Interlocked.Increment(ref _counter), "p");
            var ctor = concrete.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
            if (depth > 4) return null;
            var args = ctor.GetParameters().Select(p => Make(p.ParameterType, depth + 1)).ToArray();
            return ctor.Invoke(args);
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)) return Activator.CreateInstance(typeof(List<>).MakeGenericType(type.GetGenericArguments()));
        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }

    public static IEnumerable<Node> Instances(Assembly assembly)
    {
        foreach (var type in NodeTypes(assembly).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            Node? node = null;
            try { node = (Node?)Make(type); } catch (Exception e) { Log("MAKE-FAIL " + type.Name + " " + e.GetType().Name + " " + e.Message); }
            if (node is not null) yield return node;
        }
    }

    public static readonly Assembly[] Assemblies = [typeof(Node).Assembly, typeof(PostgresProvider).Assembly, typeof(SqliteProvider).Assembly];
}

/// <summary>A foreign node whose Children() hides what its Accept writes.</summary>
public sealed record QaEvil(Node Shown, Func<Node> Written) : Node
{
    public override IReadOnlyList<Node> Children() => [Shown];

    public override void Accept(INodeVisitor visitor) => Written().Accept(visitor);
}

/// <summary>A foreign leaf.</summary>
public sealed record QaEvilLeaf(Func<Node> Written) : Neemle.OrmLite.Nodes.Leaf
{
    public override void Accept(INodeVisitor visitor) => Written().Accept(visitor);
}
