// Provenance: ORML-333, FULL pass, round 2 (SIZ-01).
using System.Collections;
using System.Reflection;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.LiveOnlyIndex;

[Collection("GraphRegistry")]
public sealed class NeighbourRetentionReviewTests
{
    [Fact]
    public void Neighbour_regression_leaves_no_entity_roots()
    {
        static int Retained()
        {
            var map = (IDictionary)typeof(OrmMeta)
                .GetField("Map",
                    BindingFlags.NonPublic | BindingFlags.Static)!
                .GetValue(null)!;

            return map.Keys.Cast<Type>()
                .Count(t => t.FullName == "Fixture.NeighbourProbe");
        }

        var before = Retained();

        var regression = new GeneratedModelRetentionTests();
        regression
            .Loading_an_unlisted_model_keeps_the_migration_sources_registered_beside_it();

        Assert.Equal(before, Retained());
    }
}
