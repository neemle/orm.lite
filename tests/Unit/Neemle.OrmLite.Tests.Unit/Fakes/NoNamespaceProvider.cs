using System.Data.Common;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Fakes;

// A provider that supports schema diff but names no default namespace (the interface default).
internal sealed class NoNamespaceProvider : ISqlProvider, ISchemaDiffProvider
{
    public string Id => "sqlite";

    public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();

    public Task<SchemaDiffObservation> InspectAsync(DbConnection connection, SchemaDiffInspection request,
        CancellationToken ct) => throw new NotSupportedException();

    public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(DbConnection connection, SchemaDiffInspection request,
        CancellationToken ct) => throw new NotSupportedException();
}
