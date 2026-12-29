// ORML-333, §803 FULL (new pass after Architecture Decision e2290b2d), round 1: reviewer-authored test, unchanged.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.LiveOnlyIndex;

[Collection("GraphRegistry")]
public sealed class NamesakeRegistrationSizeTests
{
    [Fact]
    public void Repeating_the_namesake_regression_does_not_register_another_model()
    {
        var regression = new GeneratedModelRetentionTests();
        regression.Fixture_owned_initializer_survives_a_generated_class_namesake();
        var before = RegisteredTypes();

        regression.Fixture_owned_initializer_survives_a_generated_class_namesake();
        var after = RegisteredTypes();

        Assert.Empty(after.Except(before));
    }

    private static HashSet<Type> RegisteredTypes()
    {
        var map = (IDictionary)typeof(OrmMeta)
            .GetField("Map", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetValue(null)!;
        return map.Keys.Cast<Type>().ToHashSet();
    }
}
