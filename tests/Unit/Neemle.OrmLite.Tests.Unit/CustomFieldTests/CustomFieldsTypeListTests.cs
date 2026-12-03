using System.Reflection;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-310 AC3 and ADR D5, the pin the generator's comment promises (§803 finding F310-4, FULL round 1): the value types
/// the generator's analyzer accepts (CustomFieldsBinding.ValueTypes) are exactly the value types the runtime dispatches
/// on (CustomFieldValues.SupportedNames), in the same order, so a type added to one list only fails here.
/// </summary>
public sealed class CustomFieldsTypeListTests
{
    private static string[] List(Type owner, string type, string field) =>
        (string[])owner.Assembly.GetType(type, throwOnError: true)!
            .GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    // The generator names a type as the compiler displays it (System.Guid, System.Collections.Generic.IReadOnlyList<string>),
    // the runtime by its short name; a namespace in front of the type is the only difference to remove.
    private static string Short(string name) => Regex.Replace(name, @"^(?:[A-Za-z]+\.)+", "");

    [Fact(DisplayName = "AC3 the value types of the generator's analyzer and of the runtime are the same eleven, in the same order")]
    public void The_generator_and_the_runtime_list_the_same_value_types()
    {
        var generator = List(typeof(CustomFieldsAnalyzer), "Neemle.OrmLite.Generator.CustomFieldsBinding", "ValueTypes");
        var runtime = List(typeof(CustomFields), "Neemle.OrmLite.CustomFieldValues", "SupportedNames");

        Assert.Equal(11, runtime.Length);
        Assert.Equal(runtime, generator.Select(Short));
        Assert.All(runtime, name => Assert.DoesNotContain('.', name));
    }
}
