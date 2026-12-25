using Neemle.OrmLite;
using Xunit;
using static Neemle.OrmLite.Tests.JsonbGeneratorRun;

namespace Neemle.OrmLite.Tests.Integration.JsonbColumns;

public sealed class SqliteJsonbMappingTests
{
    [Fact]
    public void A_jsonb_column_is_read_through_FromStorage_and_bound_through_Json()
    {
        var (_, generated, output) = Run(@"
[Table(""docs"")]
public class Doc
{
    [Key] public Guid Id { get; set; }
    public Jsonb? Payload { get; set; }
}");

        Assert.Contains("Jsonb.FromStorage(r.GetString(", generated);
        Assert.Contains("OrmExec.Row(e.Id, e.Payload)", generated);
        using var command = new Microsoft.Data.Sqlite.SqliteCommand();
        Assert.Equal("{\"a\":1}", command.AddParam("x", Jsonb.Parse("{\"a\":1}")).Value);
    }
}
