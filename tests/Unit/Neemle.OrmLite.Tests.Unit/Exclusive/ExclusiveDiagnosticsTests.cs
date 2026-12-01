namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// AC-141-08: the enter and exit commands are ordinary diagnosed maintenance commands tagged Exclusive, one event each;
// a provider with no cross-process lock sends none; and no event carries connection text.
public sealed class ExclusiveDiagnosticsTests
{
    [Fact(DisplayName = "the enter and the exit command each report one Maintenance event tagged Exclusive with the" +
        " provider's text and no connection-string text")]
    public async Task One_event_per_command()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: "EXIT");

        await using (await rig.Maintenance.AcquireExclusiveAsync().Within())
        {
        }

        Assert.Collection(rig.Sink.Statements,
            enter => Check(enter, "ENTER"),
            exit => Check(exit, "EXIT"));
    }

    private static void Check(StatementEvent statement, string text)
    {
        Assert.Equal(StatementKind.Maintenance, statement.Kind);
        Assert.Equal(MaintenanceOperation.Exclusive, statement.Operation);
        Assert.Equal(text, statement.Text);
        Assert.Equal("gate-double", statement.Provider);
        Assert.Null(statement.Error);
        Assert.DoesNotContain("secret", statement.ToString(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a provider with no enter and exit sends none and reports no event")]
    public async Task No_commands_no_events()
    {
        var rig = GateRig.Of();

        await using (await rig.Maintenance.AcquireExclusiveAsync().Within())
        {
        }

        Assert.Empty(rig.Sink.Statements);
    }

    [Fact(DisplayName = "the scope's own maintenance commands are reported through the scope's connection under their" +
        " own operation tags")]
    public async Task Scope_commands_are_diagnosed()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: "EXIT");

        await using (var scope = await rig.Maintenance.AcquireExclusiveAsync().Within())
            await scope.Maintenance.VacuumAsync().Within();

        Assert.Equal(
            [MaintenanceOperation.Exclusive, MaintenanceOperation.Vacuum, MaintenanceOperation.Exclusive],
            rig.Sink.Statements.Select(s => s.Operation!.Value));
    }

    [Fact(DisplayName = "a failed enter command is one event carrying the native error, followed by the exit's own event" +
        " (the lock is uncertain once the enter was issued)")]
    public async Task Failed_enter_is_one_event()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: "EXIT");
        var failure = new GateDbException("enter");
        rig.Ops.OnExecute = (text, _) => text == "ENTER" ? Task.FromException(failure) : Task.CompletedTask;

        await Assert.ThrowsAsync<GateDbException>(() => rig.Maintenance.AcquireExclusiveAsync());

        Assert.Equal(2, rig.Sink.Statements.Count);
        var statement = rig.Sink.Statements[0];
        Assert.Same(failure, statement.Error);
        Assert.Equal(MaintenanceOperation.Exclusive, statement.Operation);
        Assert.Null(rig.Sink.Statements[1].Error);
        Assert.Equal(MaintenanceOperation.Exclusive, rig.Sink.Statements[1].Operation);
    }
}
