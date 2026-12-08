// Provenance (ORML-278, FULL, round 1): reviewer-authored test source, placed unchanged except this header. It FAILS at the head
// of the chain (690138f8) for the stated reason; DEV fixes the implementation and the test must then pass unedited (section 803.8:
// never deleted, never weakened).
using System.Collections;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class ForeignKeySnapshotAttackTests
{
    [Fact]
    public void Empty_enumerations_cannot_bypass_nonempty_validation()
    {
        var builder = ForeignKeyNodes.Builder();
        var columns = new HostileList(yieldOnce: false);
        var referenced = new HostileList(yieldOnce: false);

        AssertRefusedOrConsistent(
            builder,
            () => { builder.AddCompositeForeignKey("fk", "child", columns, "parent", referenced); });
    }

    [Fact]
    public void An_aliased_stateful_list_cannot_produce_unequal_column_counts()
    {
        var builder = ForeignKeyNodes.Builder();
        var columns = new HostileList(yieldOnce: true);

        AssertRefusedOrConsistent(
            builder,
            () => { builder.AddCompositeForeignKey("fk", "child", columns, "parent", columns); });
    }

    private static void AssertRefusedOrConsistent(MigrationBuilder builder, Action add)
    {
        var error = Record.Exception(add);

        if (error is not null)
        {
            Assert.IsAssignableFrom<ArgumentException>(error);
            Assert.Empty(builder.Nodes);
            return;
        }

        // Every element this double can supply is "a", and its indexed snapshot
        // has exactly one element. Accept either refusal or that valid shape.
        Assert.Equal(
            ForeignKeyNodes.Expected(new[] { "a" }, new[] { "a" }),
            ForeignKeyNodes.Only(builder));
    }

    private sealed class HostileList(bool yieldOnce) : IReadOnlyList<string>
    {
        private int _enumerations;

        public int Count => 1;

        public string this[int index] =>
            index == 0 ? "a" : throw new ArgumentOutOfRangeException(nameof(index));

        public IEnumerator<string> GetEnumerator()
        {
            if (yieldOnce && _enumerations++ == 0)
                yield return "a";
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
