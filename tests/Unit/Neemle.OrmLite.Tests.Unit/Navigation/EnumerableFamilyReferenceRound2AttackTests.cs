// Provenance (§3.3): ORML-178, FULL, round 2 of the new pass; reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Navigation;

public sealed class EnumerableFamilyReferenceRound2AttackTests
{
    [Theory]
    [InlineData("FamilyRoot")]
    [InlineData("FamilyVariant")]
    public void An_enumerable_family_entity_remains_a_to_one_target(
        string targetType)
    {
        var result = Generate.Run($$"""
            using System.Collections;
            using System.Collections.Generic;

            [SingleTable("attack_enumerable_family", "kind")]
            public abstract class FamilyRoot : IEnumerable<int>
            {
                public Guid Id { get; set; }

                IEnumerator<int> IEnumerable<int>.GetEnumerator() =>
                    ((IEnumerable<int>)Array.Empty<int>()).GetEnumerator();

                IEnumerator IEnumerable.GetEnumerator() =>
                    ((IEnumerable<int>)this).GetEnumerator();
            }

            [Variant("leaf")]
            public sealed class FamilyVariant : FamilyRoot
            {
            }

            [Table("attack_family_holders")]
            public sealed class Holder
            {
                public Guid Id { get; set; }
                public Guid TargetId { get; set; }

                [Reference(nameof(TargetId))]
                public {{targetType}}? Target { get; set; }
            }

            public static class ExistingConsumer
            {
                public static System.Threading.Tasks.Task Load(
                    OrmContext db,
                    System.Data.Common.DbConnection connection,
                    Holder holder) =>
                    Neemle.OrmLite.Generated.HolderOrm.LoadTargetAsync(
                        db, connection, holder);
            }
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains("LoadTargetAsync", result.Text);
    }
}
