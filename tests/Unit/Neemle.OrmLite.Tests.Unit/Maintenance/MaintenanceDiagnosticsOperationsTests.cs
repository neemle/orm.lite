using System.Diagnostics;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.2 step 5: one diagnosed event per command, kind Maintenance with the operation tag, and no connection text.
public sealed class MaintenanceDiagnosticsOperationsTests
{
    public static TheoryData<string, MaintenanceOperation, string> Operations() => new()
    {
        { "VacuumAsync", MaintenanceOperation.Vacuum, "vacuum" },
        { "AnalyzeAsync", MaintenanceOperation.Analyze, "analyze *" },
        { "ReindexAsync", MaintenanceOperation.Reindex, "reindex *" },
        { "CheckIntegrityAsync", MaintenanceOperation.IntegrityCheck, "integrity 100" },
    };

    [Theory(DisplayName = "each call reports exactly one Maintenance event naming its operation, with the provider's text and no connection-string text")]
    [MemberData(nameof(Operations))]
    public async Task One_event(string operation, MaintenanceOperation tag, string text)
    {
        var rig = Rig.Of();

        await Fixtures.Call(operation)(rig.Maintenance, default);

        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Equal(StatementKind.Maintenance, statement.Kind);
        Assert.Equal(tag, statement.Operation);
        Assert.Equal(text, statement.Text);
        Assert.Equal("scripted", statement.Provider);
        Assert.Null(statement.Error);
        Assert.DoesNotContain("secret", statement.ToString(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a failed command is still one event, carrying the native error")]
    public async Task Failed_event()
    {
        var failure = new InvalidOperationException("execute");
        var rig = Rig.Of();
        rig.Ops.ExecuteFailure = failure;

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Maintenance.AnalyzeAsync());

        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Same(failure, statement.Error);
        Assert.Equal(MaintenanceOperation.Analyze, statement.Operation);
    }
}
