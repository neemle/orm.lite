using System.Collections;
using System.Collections.Immutable;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// The equality the incremental pipeline relies on. The type is internal and the generator grants no friend assembly.
public sealed class EquatableArrayTests
{
    private static readonly Type Closed = Slice.Internal("EquatableArray`1").MakeGenericType(typeof(string));

    [Fact(DisplayName = "an array equals one with the same items in the same order, and nothing else")]
    public void Equality_is_by_items()
    {
        var array = Of("x", "y");

        var twin = array.Equals(Of("x", "y"));
        Assert.True(twin);
        Assert.Equal(Of("x", "y").GetHashCode(), array.GetHashCode());
        foreach (var other in new object?[] { Of("y", "x"), Of("x", "z"), Of("x"), Of("x", "y", "z"), "x", null })
        {
            var same = array.Equals(other);
            Assert.False(same, other?.ToString() ?? "null");
        }
    }

    [Fact(DisplayName = "the default value is the empty array")]
    public void The_default_is_empty()
    {
        var unset = Activator.CreateInstance(Closed)!;

        var empty = unset.Equals(Of());
        Assert.True(empty);
        Assert.Equal(Of().GetHashCode(), unset.GetHashCode());
        Slice.InOrder([], Untyped(unset));
    }

    [Fact(DisplayName = "the untyped enumeration gives the items in order")]
    public void The_untyped_enumeration_gives_the_items()
    {
        Slice.InOrder(["x", "y"], Untyped(Of("x", "y")));
    }

    private static object Of(params string[] items) =>
        Activator.CreateInstance(Closed, ImmutableArray.Create(items))!;

    private static List<string> Untyped(object array)
    {
        var items = new List<string>();
        foreach (var item in (IEnumerable)array) items.Add((string)item!);
        return items;
    }
}
