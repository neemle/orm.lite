using System.Reflection;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 AC5 U5 on the Unit tier: no public member of the two builders, or of the two members IndexCondition gained, takes
// SQL text, a node or a fragment. A string parameter is audited by name: it is a column name or a text value and nothing
// else. The types have no public constructor, so the only way in is a factory.
public sealed class ColumnExpressionSurfaceTests
{
    private static readonly Type[] Builders = [typeof(ColumnValue), typeof(ColumnPredicate)];

    // The strings that may be taken: each is a name written as a quoted name, or a text written as a typed literal.
    // Keyed by the whole signature, so an overload that is added later is not audited by the name of another.
    private static readonly HashSet<string> AuditedStrings =
    [
        "Neemle.OrmLite.ColumnValue.Column(System.String) name",
        "Neemle.OrmLite.ColumnValue.Column(System.String,System.String) source",
        "Neemle.OrmLite.ColumnValue.Column(System.String,System.String) name",
        "Neemle.OrmLite.ColumnValue.Text(System.String) value",
        "Neemle.OrmLite.ColumnValue.JsonKeyValue(System.String,Neemle.OrmLite.JsonKey,Neemle.OrmLite.JsonValueOrder) column",
    ];

    private static readonly string[] Providers = ["Postgres", "Sqlite", "Npgsql", "SqlServer", "MsSql", "MySql", "Oracle"];

    private static IEnumerable<MethodBase> Members()
    {
        foreach (var type in Builders)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                yield return method;
            foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
                yield return constructor;
        }
        yield return typeof(IndexCondition).GetMethod(nameof(IndexCondition.ToPredicate))!;
        yield return typeof(IndexCondition).GetMethod("op_Implicit", [typeof(IndexCondition)])!;
    }

    private static bool Allowed(Type type)
    {
        if (type.IsArray) return Allowed(type.GetElementType()!);
        return type == typeof(ColumnValue) || type == typeof(ColumnPredicate) || type == typeof(IndexCondition)
            || type == typeof(Guid) || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(JsonKey)
            || type == typeof(long) || type == typeof(decimal) || type == typeof(bool) || type.IsEnum;
    }

    [Fact(DisplayName = "ORML-280 AC5 every parameter of every public member is a typed value; a string is one of the audited names or texts")]
    public void Parameters_are_typed()
    {
        var checkedStrings = new HashSet<string>();
        foreach (var member in Members())
            foreach (var parameter in member.GetParameters())
            {
                var where = member.DeclaringType!.FullName + "." + member.Name + "("
                    + string.Join(",", member.GetParameters().Select(p => p.ParameterType.FullName)) + ") " + parameter.Name;
                Assert.False(typeof(Node).IsAssignableFrom(parameter.ParameterType), where + " takes a node");
                if (parameter.ParameterType == typeof(string))
                {
                    Assert.Contains(where, AuditedStrings);
                    checkedStrings.Add(where);
                }
                else if (member.Name == nameof(object.Equals) && parameter.ParameterType == typeof(object)) continue;
                else Assert.True(Allowed(parameter.ParameterType), where + " takes " + parameter.ParameterType);
            }
        Assert.Equal(AuditedStrings.Order(), checkedStrings.Order());
    }

    [Fact(DisplayName = "ORML-280 AC5 the builders have no public constructor, field, property or nested type: a term is made by a factory only")]
    public void Only_factories_make_a_term()
    {
        foreach (var type in Builders)
        {
            Assert.Empty(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
            Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static));
            Assert.Empty(type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static));
            Assert.Empty(type.GetNestedTypes(BindingFlags.Public));
            Assert.True(type.IsSealed);
        }
    }

    [Fact(DisplayName = "ORML-280 AC5 the only member that hands out a node returns it and takes none; no member returns a node-taking type")]
    public void Nodes_only_leave()
    {
        foreach (var member in Members().OfType<MethodInfo>())
            if (typeof(Node).IsAssignableFrom(member.ReturnType))
            {
                Assert.Equal(nameof(ColumnValue.ToNode), member.Name);
                Assert.Empty(member.GetParameters());
            }
            else Assert.Contains(member.ReturnType, new[] { typeof(ColumnValue), typeof(ColumnPredicate), typeof(bool), typeof(int), typeof(string) });
    }

    [Fact(DisplayName = "ORML-280 CX2 no public member names a provider")]
    public void No_member_names_a_provider()
    {
        foreach (var member in Members())
            Assert.DoesNotContain(Providers, p => member.Name.Contains(p, StringComparison.OrdinalIgnoreCase));
        foreach (var type in Builders)
            Assert.DoesNotContain(Providers, p => type.Name.Contains(p, StringComparison.OrdinalIgnoreCase));
    }

    [Fact(DisplayName = "ORML-280 AC5 the builders hold their tree as a node of the Runtime only: the audited members exist exactly as named")]
    public void The_audit_names_the_members()
    {
        var names = Members().OfType<MethodInfo>().Select(m => m.Name).ToHashSet();

        foreach (var expected in new[]
        {
            "Column", "Text", "Integer", "Decimal", "Bool", "Uuid", "Timestamp", "NullLiteral", "Now", "Lower", "Length",
            "Coalesce", "JsonKeyValue", "ToNode", "Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual",
            "IsNull", "IsNotNull", "In", "And", "Or", "Not", "Always", "op_BitwiseAnd", "op_BitwiseOr", "op_LogicalNot",
            "ToPredicate", "op_Implicit",
        })
            Assert.Contains(expected, names);
    }
}
