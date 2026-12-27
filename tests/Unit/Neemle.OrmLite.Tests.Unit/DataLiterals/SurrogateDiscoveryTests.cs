// Provenance: ORML-335, section 803 FULL pass, round 2.
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Neemle.OrmLite.Tests.Unit.DataLiterals;

public sealed class SurrogateDiscoveryTests
{
    private sealed class Sink : LongLivedMarshalByRefObject, IMessageSink
    {
        public bool OnMessage(IMessageSinkMessage message) => true;
    }

    [Fact]
    public void Every_surrogate_row_has_a_distinct_xunit_id()
    {
        var type = typeof(NulLiteralRefusalTests);
        var method = type.GetMethod(nameof(
            NulLiteralRefusalTests.A_lone_surrogate_is_refused_by_name))!;

        var assembly = new TestAssembly(Reflector.Wrap(type.Assembly));
        var collection = new TestCollection(assembly, null!, "surrogates");
        var testClass = new TestClass(collection, Reflector.Wrap(type));
        var testMethod = new TestMethod(testClass, Reflector.Wrap(method));
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var row in NulLiteralRefusalTests.LoneSurrogates())
        {
            using var testCase = new XunitTestCase(
                new Sink(),
                TestMethodDisplay.ClassAndMethod,
                TestMethodDisplayOptions.None,
                testMethod,
                row);

            Assert.True(seen.Add(testCase.UniqueID), testCase.DisplayName);
        }
    }
}
