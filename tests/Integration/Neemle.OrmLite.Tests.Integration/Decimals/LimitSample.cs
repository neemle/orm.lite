namespace Neemle.OrmLite.Tests.Integration.Decimals;

[Table("agg_limit")]
public sealed class LimitSample
{
    [Key] public long Id { get; set; }

    public long Bucket { get; set; }

    [Numeric(28, 1)] public decimal? One { get; set; }

    [Numeric(28, 2)] public decimal? Two { get; set; }

    [Numeric(28, 3)] public decimal? Three { get; set; }

    [Numeric(28, 4)] public decimal? Four { get; set; }
}
