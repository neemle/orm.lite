using System.Reflection;
using Xunit.Sdk;

namespace Neemle.OrmLite.Tests.Unit.Purity;

// ORML-318 AC-G3.2: the SQLite load probe fires. The verdict is proved on name sets, and once on a real load of the provider
// assembly (the probe skips this class, which loads it on purpose).
// The collection runs alone (it loads the provider for real, and a test running at the same moment would see that load).
[CollectionDefinition(Collection, DisableParallelization = true)]
public sealed class SqliteLoadProbeCollection
{
    internal const string Collection = "SqliteLoadProbe";
}

[Collection(SqliteLoadProbeCollection.Collection)]
public sealed class SqliteLoadProbeProofTests
{
    private const string Provider = "SQLitePCLRaw.provider.e_sqlite3";

    [Fact(DisplayName = "a provider that is loaded now and was not loaded before fails the verdict")]
    public void A_new_provider_fails() =>
        Assert.Contains(Provider, SqliteLoadProbeAttribute.Verdict(new HashSet<string>(), [Provider, "xunit.core"]));

    [Fact(DisplayName = "no provider, an unrelated assembly or a provider that was already loaded passes the verdict")]
    public void No_new_provider_passes()
    {
        Assert.Null(SqliteLoadProbeAttribute.Verdict(new HashSet<string>(), ["xunit.core", "SQLitePCLRaw.core"]));
        Assert.Null(SqliteLoadProbeAttribute.Verdict(new HashSet<string> { Provider }, [Provider]));
    }

    [Fact(DisplayName = "the probe fails the test during which the SQLite native provider assembly really loads")]
    public void The_probe_fires_on_a_real_load()
    {
        Assert.DoesNotContain(Provider, SqliteLoadProbeAttribute.Loaded());
        var probe = new SqliteLoadProbeAttribute();
        // the probe does not judge a test of this class (it loads the provider on purpose, here), so the verdict is read for
        // the method of another class, with the same snapshot and the same code path
        var starter = typeof(Starter).GetMethod(nameof(Starter.Start))!;
        probe.Before(starter);
        Assembly.Load(Provider);
        var failure = Assert.Throws<XunitException>(() => probe.After(starter));
        Assert.Contains(Provider, failure.Message);
        // the snapshot is consumed by the After: a second After judges nothing
        probe.After(starter);
    }

    private sealed class Starter
    {
        public void Start()
        {
        }
    }

    [Fact(DisplayName = "the probe attribute is applied to the whole Unit assembly")]
    public void The_probe_is_assembly_wide() =>
        Assert.Contains(typeof(SqliteLoadProbeProofTests).Assembly.GetCustomAttributes<BeforeAfterTestAttribute>(),
            a => a is SqliteLoadProbeAttribute);
}
