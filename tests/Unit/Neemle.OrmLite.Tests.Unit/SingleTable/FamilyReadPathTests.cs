using System.Reflection;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// The read paths outside Query<T> that a family takes, on a data source that is never opened: a graph request is
// planned for a variant target and for the root (the variant's kind filter is a literal, so it takes no bind slot and
// the plan reaches the data source), and a family is no source of a typed join. The rows these paths read are checked
// on real engines in the Integration tier (VariantGraphReferenceReviewTests, FamilyRelationTests).
[Collection("GraphRegistry")]
public sealed class FamilyReadPathTests
{
    private const string Source = """
        using System.Collections.Generic;
        using System.Data.Common;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } }
        [Variant("a")] public sealed class A : R { }
        [Variant("b")] public sealed class B : R { }

        [Table("h")]
        public class Holder
        {
            public Guid Id { get; set; }
            public Guid BId { get; set; }
            public Guid RId { get; set; }
            [Reference(nameof(BId))] public B? Target { get; set; }
            [Reference(nameof(RId))] public R? Owner { get; set; }
        }

        public sealed class NoSource : DbDataSource
        {
            public override string ConnectionString => "";
            protected override DbConnection CreateDbConnection() => throw new InvalidOperationException("never opened");
        }

        public static class Probe
        {
            private static OrmContext Db() => new(new NoSource(), Neemle.OrmLite.Postgres.PostgresProvider.Instance);

            private static GraphLimits Limits() => new(new GraphTraversalLimits(1, 1, 1), new GraphWorkLimits(10, 10, 10));

            public static async Task<string> GraphAsync(bool variant)
            {
                var request = variant
                    ? new GraphRequest<Holder>(Limits(), HolderOrm.Paths.Target)
                    : new GraphRequest<Holder>(Limits(), HolderOrm.Paths.Owner);
                try { await HolderOrm.Query(Db()).ToGraphListAsync(request); return "read"; }
                catch (InvalidOperationException e) { return e.Message; }
            }

            public static string Join(bool variant)
            {
                try
                {
                    _ = variant ? (object)AOrm.Query(Db()).AsJoinSource("a") : ROrm.Query(Db()).AsJoinSource("r");
                    return "source";
                }
                catch (JoinReadException e) { return e.Error.ToString(); }
            }
        }
        """;

    private static readonly Lazy<Assembly> Fixture = new(() => MappingGenerator.Run(Source).Load());

    private static MethodInfo Probe(string name) =>
        Fixture.Value.GetType("Fixture.Probe", throwOnError: true)!.GetMethod(name)!;

    [Theory(DisplayName = "a graph request to a variant or to the root is planned and reaches the data source")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Graph_requests_reach_the_source(bool variant)
    {
        var message = await (Task<string>)Probe("GraphAsync").Invoke(null, [variant])!;

        Assert.Equal("never opened", message);
    }

    [Theory(DisplayName = "neither a variant nor the root of a family is a typed join source")]
    [InlineData(true)]
    [InlineData(false)]
    public void Families_are_no_join_source(bool variant)
    {
        Assert.Equal("UnsupportedSource", Probe("Join").Invoke(null, [variant]));
    }
}
