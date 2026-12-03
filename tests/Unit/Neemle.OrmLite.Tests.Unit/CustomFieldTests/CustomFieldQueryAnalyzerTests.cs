using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-311 AC5 on the generator's analyzer (Unit tier, the analyzer runs in this process): ORMLITE060 names a call of
/// Db.CustomField whose T is a compile-time type outside the comparable nine, and a constant field name outside the grammar
/// at any of the three markers; a supported T, a nullable of one, a type parameter and a name that is not a constant are
/// accepted. The two lists of comparable types, the generator's and the runtime's, are the same.
/// </summary>
public sealed class CustomFieldQueryAnalyzerTests
{
    private static string Source(string body) => """
        using System.Collections.Generic;
        public sealed class Doc { public System.Guid Id { get; set; } public CustomFields Fields { get; set; } = new(); }
        public static class Use
        {
            public static void Run(Query<Doc> q, string dynamicName, List<string> concrete)
            {
        """ + body + """

            }
            public static void Generic<TValue>(Query<Doc> q) { q.Where(d => Db.CustomField<TValue>(d.Fields, "a") != null); }
        }
        """;

    private static IReadOnlyList<Diagnostic> Found(string body) =>
        [.. Generate.Analyze(new CustomFieldsAnalyzer(), Source(body)).Where(d => d.Id == "ORMLITE060")];

    [Fact(DisplayName = "AC5 every comparable type, its nullable form and a type parameter are accepted, with a good constant name or none")]
    public void The_nine_types_are_accepted()
    {
        var body = string.Concat(new[]
        {
            "string", "bool", "int", "long", "decimal", "double", "System.Guid", "System.DateOnly", "System.DateTimeOffset",
            "bool?", "int?", "long?", "decimal?", "double?", "System.Guid?", "System.DateOnly?", "System.DateTimeOffset?", "string?",
        }.Select(t => $"q.Where(d => Db.CustomField<{t}>(d.Fields, \"Name_9\") != null); q.OrderBy(d => Db.CustomField<{t}>(d.Fields, dynamicName));\n"))
            + "q.Where(d => Db.CustomFieldHas(d.Fields, \"_\") && Db.CustomFieldContains(d.Fields, \"" + new string('a', 63) + "\", \"v\") && Db.CustomFieldHas(d.Fields, dynamicName));";

        Assert.Empty(Found(body));
    }

    [Theory(DisplayName = "AC5 a compile-time T outside the nine is ORMLITE060 naming the call, the type and the comparable list")]
    [InlineData("q.Where(d => Db.CustomField<System.DateTime>(d.Fields, \"a\") != null);", "Db.CustomField<System.DateTime>", "System.DateTime")]
    [InlineData("q.Where(d => Db.CustomField<System.DateTime?>(d.Fields, \"a\") != null);", "Db.CustomField<System.DateTime>", "System.DateTime")]
    [InlineData("q.OrderBy(d => Db.CustomField<float>(d.Fields, \"a\"));", "Db.CustomField<float>", "float")]
    [InlineData("q.OrderBy(d => Db.CustomField<short>(d.Fields, \"a\"));", "Db.CustomField<short>", "short")]
    [InlineData("q.OrderBy(d => Db.CustomField<IReadOnlyList<string>>(d.Fields, \"a\"));", "Db.CustomField<System.Collections.Generic.IReadOnlyList<string>>", "System.Collections.Generic.IReadOnlyList<string>")]
    [InlineData("q.OrderBy(d => Db.CustomField<Neemle.JsonLite.JsonLiteValue>(d.Fields, \"a\"));", "Db.CustomField<Neemle.JsonLite.JsonLiteValue>", "Neemle.JsonLite.JsonLiteValue")]
    [InlineData("q.OrderBy(d => Db.CustomField<object>(d.Fields, \"a\"));", "Db.CustomField<object>", "object")]
    [InlineData("q.OrderBy(d => Db.CustomField<string[]>(d.Fields, \"a\"));", "Db.CustomField<string[]>", "string[]")]
    [InlineData("q.OrderBy(d => Db.CustomField<List<string>>(d.Fields, \"a\"));", "Db.CustomField<System.Collections.Generic.List<string>>", "System.Collections.Generic.List<string>")]
    public void An_unsupported_type_is_named(string call, string shown, string type)
    {
        var found = Assert.Single(Found(call));

        Assert.Equal(DiagnosticSeverity.Error, found.Severity);
        Assert.Contains("'" + shown + "'", found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'" + type + "' is not a type a custom field can be compared", found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("string, bool, int, long, decimal, double, Guid, DateOnly and DateTimeOffset", found.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC5 a constant name outside the grammar is ORMLITE060 at each marker, naming the name; a long or hostile name is shown cut and without control characters")]
    [InlineData("q.Where(d => Db.CustomField<int>(d.Fields, \"1a\") > 1);", "Db.CustomField", "1a")]
    [InlineData("q.Where(d => Db.CustomFieldHas(d.Fields, \"a-b\"));", "Db.CustomFieldHas", "a-b")]
    [InlineData("q.Where(d => Db.CustomFieldContains(d.Fields, \"\", \"v\"));", "Db.CustomFieldContains", "")]
    [InlineData("q.OrderBy(d => Db.CustomField<int>(d.Fields, \"caf\\u00e9\"));", "Db.CustomField", "café")]
    [InlineData("q.Where(d => Db.CustomFieldHas(d.Fields, \"x'; DROP TABLE t; --\"));", "Db.CustomFieldHas", "x'; DROP TABLE t; --")]
    [InlineData("q.Where(d => Db.CustomFieldHas(d.Fields, \"a\\nb\"));", "Db.CustomFieldHas", "a?b")]
    [InlineData("q.Where(d => Db.CustomFieldHas(d.Fields, \"" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" + "\"));", "Db.CustomFieldHas", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa...")]
    public void A_bad_constant_name_is_named(string call, string shown, string name)
    {
        var found = Assert.Single(Found(call));

        Assert.Equal(DiagnosticSeverity.Error, found.Severity);
        Assert.Contains("'" + shown + "'", found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("the custom field name '" + name + "' is not valid", found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("[A-Za-z_][A-Za-z0-9_]{0,62}", found.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC5 a bad name and a bad type in one call are two diagnostics, one each")]
    public void A_bad_name_and_a_bad_type_are_two()
    {
        var found = Found("q.OrderBy(d => Db.CustomField<float>(d.Fields, \"1\"));");

        Assert.Equal(2, found.Count);
        Assert.Single(found, d => d.GetMessage().Contains("the custom field name", StringComparison.Ordinal));
        Assert.Single(found, d => d.GetMessage().Contains("'float' is not a type", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "AC5 other Db members, the CustomFields bag's own methods and a call outside Db raise no ORMLITE060")]
    public void Nothing_else_is_reported()
    {
        Assert.Empty(Found("q.Where(d => Db.JsonHasKey(d.Fields.Count > 0 ? null : (Jsonb?)null, \"1a\")); q.Where(d => d.Id == System.Guid.Empty);"));
    }

    private static string[] List(Type owner, string type, string field) =>
        (string[])owner.Assembly.GetType(type, throwOnError: true)!
            .GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    private static string Short(string name) => Regex.Replace(name, @"^(?:[A-Za-z]+\.)+", "");

    [Fact(DisplayName = "AC5 the comparable types of the generator's analyzer and of the runtime are the same nine, in the same order")]
    public void The_generator_and_the_runtime_list_the_same_comparable_types()
    {
        var generator = List(typeof(CustomFieldsAnalyzer), "Neemle.OrmLite.Generator.CustomFieldsBinding", "ComparableTypes");
        var runtime = List(typeof(CustomFields), "Neemle.OrmLite.CustomFieldKinds", "ComparableNames");

        Assert.Equal(9, runtime.Length);
        Assert.Equal(runtime, generator.Select(Short));
    }
}
