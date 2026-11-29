// Provenance (§3.3): ORML-122, FULL pass, round 2; reviewer-authored, placed unchanged.
// HELD (§803.8): finding R2-6 was decided against this contract by the orchestrator. The all-NULL-reads-as-null rule
// applies only to a nullable container (Address?), and a non-nullable container that holds null is refused with an
// ArgumentException. The routing record is comment 4de4a8e1 on ORML-122. EmbeddedGeneratorTests pins the decided contract. The only
// edits are this header, the Skip constant and its two uses; both facts are allow-listed in tests/unit-allowlist.txt.
using System;
using System.Data;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Embedded;

public sealed class EmbeddedNullContractReviewTests
{
    private const string Held = "HELD (§803.8): contract changed by the orchestrator's R2-6 decision; the all-NULL rule "
        + "is for nullable containers only (routing record 4de4a8e1 on ORML-122, §803 ORML-122 FULL round 2).";

    private const string Source = """
        public class Address
        {
            public string? City { get; set; }
        }

        [Table("review_embedded_null")]
        public class Customer
        {
            public Guid Id { get; set; }

            [Embedded("home")]
            public Address Home { get; set; } = new();
        }
        """;

    [Fact(Skip = Held)]
    public void All_null_leaves_read_as_null()
    {
        var api = new GeneratedApi(MappingGenerator.Run(Source).Load(), "Customer");
        using var table = new DataTable();
        table.Columns.Add("id", typeof(Guid));
        table.Columns.Add("home_city", typeof(string));
        table.Rows.Add(Guid.Empty, DBNull.Value);
        using var reader = table.CreateDataReader();
        Assert.True(reader.Read());

        var customer = api.Map(reader);

        Assert.Null(customer.GetType().GetProperty("Home")!.GetValue(customer));
    }

    [Fact(Skip = Held)]
    public void A_null_container_writes_null_leaves()
    {
        var api = new GeneratedApi(MappingGenerator.Run(Source).Load(), "Customer");
        var customer = Activator.CreateInstance(api.Model("Customer"))!;
        customer.GetType().GetProperty("Home")!.SetValue(customer, null);

        Assert.Equal(new object?[] { Guid.Empty, null }, api.Values(customer));
    }
}
