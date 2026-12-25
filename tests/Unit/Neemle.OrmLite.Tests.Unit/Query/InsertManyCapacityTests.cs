using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Query;

public sealed class InsertManyCapacityTests
{
    [Fact(DisplayName = "the PostgreSQL provider reports the protocol's 65535 bind parameters per statement")]
    public void Postgres_provider_capacity_is_the_protocol_limit()
    {
        Assert.Equal(65535, PostgresProvider.Instance.MaxBindParameters);
    }
}
