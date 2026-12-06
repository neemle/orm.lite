// §803 reviewer test of ORML-434 (FULL, round 1, F10-B4), admitted as written; the only edit is this header.
// Provenance: item ORML-434, pass FULL, round 1. Admitted with its fix: red before it, green after.
// Witness: with the owned-name rule resolved before the walk, a provider whose serializer is not ready raised its own
// exception from DdlCompiler.Validate instead of the argument error that names the field.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// DdlCompiler.Validate refused a hand-built node's bad argument before any provider was asked. The owned-name rule
// is now resolved before the walk, so a provider whose serializer is not ready decides which exception the caller
// sees.
public sealed class ValidateSerializerIndependenceTests
{
    private sealed class Unconfigured : ISqlProvider
    {
        public string Id => "unconfigured";

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() =>
            throw new NotSupportedException("the serializer needs a schema first.");

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            Task.CompletedTask;
    }

    [Fact(DisplayName = "a bad argument is named by an argument error even for a provider whose serializer is not "
        + "ready")]
    public void The_argument_error_comes_first()
    {
        var refusal = Assert.Throws<ArgumentException>(() =>
            DdlCompiler.Validate(new SetComment("docs", null, ""), new Unconfigured()));

        Assert.Equal("Text", refusal.ParamName);
    }
}
