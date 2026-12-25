// Provenance (item ORML-407, pass FULL, round 1): reviewer proposal, written from its recorded input and assertions.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.IdentifierNames;

public sealed class QuotedDotLimitAttackTests
{
    private static readonly string Function = "\"" + new string('a', 32) + "." + new string('b', 32) + "\"";

    [Fact(DisplayName = "the serializer on its own refuses a quoted 65-byte name that holds a dot")]
    public void The_serializer_refuses_it()
    {
        var call = new PgCall(Function, NodeList.Empty);

        Assert.Throws<IdentifierTooLongException>(() => new PostgresSerializer().Serialize(call));
    }

    [Fact(DisplayName = "DdlCompiler.Validate refuses a quoted 65-byte name that holds a dot")]
    public void Validate_refuses_it()
    {
        var call = new PgCall(Function, NodeList.Empty);

        Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(call, PostgresProvider.Instance));
    }
}
