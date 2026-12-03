using System.Linq.Expressions;
using System.Reflection;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>
/// ORML-291 U7 (AC14, CX4): the public surface the item adds is exactly four members and nine types, and no member of it takes SQL
/// text, a node, an expression or a statement: the only strings are the table name and column names, in an audited table. Every
/// constructor of a result type is internal, so a caller cannot build a row, and no public name holds a provider name.
/// </summary>
public sealed class TableReadSurfaceTests
{
    private static readonly Type[] Added =
    [
        typeof(TableReadOptions), typeof(TableOrder), typeof(TableReadResult), typeof(TableSchema), typeof(TableColumnInfo),
        typeof(TableValueKind), typeof(TableRow), typeof(TableReadError), typeof(TableReadException),
    ];

    private static IEnumerable<(string Owner, MethodBase Member)> Members()
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in Added)
        {
            foreach (var method in type.GetMethods(All)) yield return (type.Name, method);
            foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)) yield return (type.Name, constructor);
        }
        foreach (var type in new[] { typeof(OrmContext), typeof(UnitOfWork) })
            foreach (var method in type.GetMethods(All).Where(m => m.Name is "ReadTableAsync" or "StreamTableAsync"))
                yield return (type.Name, method);
    }

    [Fact(DisplayName = "ORML-291 AC14 each of OrmContext and UnitOfWork gains exactly ReadTableAsync and StreamTableAsync, and the item adds exactly nine public types")]
    public void Four_members_and_nine_types()
    {
        foreach (var type in new[] { typeof(OrmContext), typeof(UnitOfWork) })
            Assert.Equal(["ReadTableAsync", "StreamTableAsync"],
                type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Where(m => m.Name.Contains("Table", StringComparison.Ordinal) && m.Name.EndsWith("Async", StringComparison.Ordinal))
                    .Select(m => m.Name).Order(StringComparer.Ordinal));
        var tableTypes = typeof(OrmContext).Assembly.GetExportedTypes()
            .Where(t => t.Namespace == "Neemle.OrmLite" && (t.Name.StartsWith("TableRead", StringComparison.Ordinal) || t.Name.StartsWith("TableRow", StringComparison.Ordinal)
                || t.Name is "TableOrder" or "TableSchema" or "TableColumnInfo" or "TableValueKind"))
            .Select(t => t.Name).Order(StringComparer.Ordinal);
        Assert.Equal(Added.Select(t => t.Name).Order(StringComparer.Ordinal), tableTypes);
    }

    // The audited table: the members whose parameter is a name the caller types, and the name of that parameter.
    private static readonly (string Owner, string Member, string Parameter)[] Audited =
    [
        ("OrmContext", "ReadTableAsync", "table"), ("OrmContext", "StreamTableAsync", "table"),
        ("UnitOfWork", "ReadTableAsync", "table"), ("UnitOfWork", "StreamTableAsync", "table"),
        ("TableOrder", ".ctor", "Column"), ("TableOrder", "set_Column", "value"), ("TableSchema", "IndexOf", "column"),
        ("TableRow", "get_Item", "column"),
    ];

    [Fact(DisplayName = "ORML-291 AC14 no public member of the item takes a Node, an expression, a statement or a delegate, and its only strings are the audited table and column names")]
    public void No_member_takes_sql_text()
    {
        var found = new List<(string Owner, string Member, string Parameter)>();
        foreach (var (owner, member) in Members())
            foreach (var parameter in member.GetParameters())
            {
                var type = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
                Assert.False(typeof(Node).IsAssignableFrom(type) || typeof(Expression).IsAssignableFrom(type) || type == typeof(Statement)
                    || typeof(Delegate).IsAssignableFrom(type), owner + "." + member.Name + "(" + parameter.Name + ")");
                if (type == typeof(string) && !parameter.IsOut) found.Add((owner, member.Name, parameter.Name!));
            }
        foreach (var property in Added.SelectMany(t => t.GetProperties()))
            Assert.False(typeof(Node).IsAssignableFrom(property.PropertyType) || typeof(Expression).IsAssignableFrom(property.PropertyType),
                property.DeclaringType!.Name + "." + property.Name);

        Assert.Equal(Audited.Order().ToList(), found.Order().ToList());
    }

    [Fact(DisplayName = "ORML-291 AC14 every constructor of a result type is internal, and the options and the order are the only types a caller builds")]
    public void Result_constructors_are_internal()
    {
        foreach (var type in new[] { typeof(TableReadResult), typeof(TableSchema), typeof(TableColumnInfo), typeof(TableRow), typeof(TableReadException) })
            Assert.Empty(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.Single(typeof(TableReadOptions).GetConstructors(), c => c.GetParameters().Length == 0);
        Assert.NotNull(new TableReadOptions());
        Assert.Equal(("id", true), (new TableOrder("id", true).Column, new TableOrder("id", true).Descending));
        Assert.False(new TableOrder("id").Descending);
    }

    [Fact(DisplayName = "ORML-291 CX2 no public name of the item holds a provider name")]
    public void No_provider_name()
    {
        var names = Added.SelectMany(t => new[] { t.Name }.Concat(t.GetMembers().Select(m => m.Name))
            .Concat(t.IsEnum ? Enum.GetNames(t) : [])).Concat(["ReadTableAsync", "StreamTableAsync"]);

        Assert.DoesNotContain(names, n => n.Contains("sqlite", StringComparison.OrdinalIgnoreCase) || n.Contains("postgres", StringComparison.OrdinalIgnoreCase)
            || n.Contains("pg", StringComparison.OrdinalIgnoreCase));
    }
}
