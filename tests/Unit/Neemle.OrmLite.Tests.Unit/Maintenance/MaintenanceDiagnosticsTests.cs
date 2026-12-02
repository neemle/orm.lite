using System.Diagnostics;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.2 step 5: one diagnosed event per command, kind Maintenance with the operation tag, and no connection text.
public sealed class MaintenanceDiagnosticsTests
{
    [Fact(DisplayName = "each call reports exactly one Maintenance event naming its operation, with the provider's" +
        " text and no connection-string text")]
    public async Task One_event()
    {
        var rig = Rig.Of();

        await rig.Maintenance.CheckpointAsync();

        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Equal(StatementKind.Maintenance, statement.Kind);
        Assert.Equal(MaintenanceOperation.Checkpoint, statement.Operation);
        Assert.Equal("checkpoint", statement.Text);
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

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Maintenance.CheckpointAsync());

        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Same(failure, statement.Error);
        Assert.Equal(MaintenanceOperation.Checkpoint, statement.Operation);
    }

    [Fact(DisplayName = "the statement activity carries the operation's name in the orm.operation tag")]
    public async Task Activity_tag()
    {
        var rig = Rig.Of();
        var tags = new List<object?>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Neemle.OrmLite",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => tags.Add(activity.GetTagItem("orm.operation")),
        };
        ActivitySource.AddActivityListener(listener);

        await rig.Maintenance.CheckpointAsync();

        Assert.Contains("Checkpoint", tags);
    }

    [Fact(DisplayName = "the event is reported after the provider's read, and the reader is already disposed")]
    public async Task Event_follows_the_read_and_the_reader_disposal()
    {
        var rig = Rig.Of();
        IReadOnlyList<string>? journalAtEvent = null;
        bool? readerClosedAtEvent = null;
        rig.Sink.Observe = _ =>
        {
            journalAtEvent = [.. rig.Journal.Entries];
            readerClosedAtEvent = rig.Ops.Commands[0].Reader!.IsClosed;
        };

        await rig.Maintenance.CheckpointAsync();

        Assert.NotNull(journalAtEvent);
        Assert.Contains("read", journalAtEvent);
        Assert.True(readerClosedAtEvent);
        Assert.Single(rig.Sink.Statements);
    }

    [Fact(DisplayName = "the event's Elapsed contains the time the provider spends reading the answer")]
    public async Task Elapsed_contains_the_read()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { ReadSpin = TimeSpan.FromMilliseconds(25) });

        await rig.Maintenance.CheckpointAsync();

        // The read measured its own span on the Stopwatch, so the event interval contains it by construction: the
        // assertion cannot fail on a statement that spans the read, and fails on one that ends when the reader opens.
        var span = rig.Scripted.ReadSpan;
        Assert.True(span >= TimeSpan.FromMilliseconds(25), "the read must have spun for its span: " + span);
        var statement = Assert.Single(rig.Sink.Statements);
        Assert.True(statement.Elapsed >= span, "Elapsed " + statement.Elapsed + " is shorter than the read " + span);
    }

    [Fact(DisplayName = "the statement activity ends after the provider's read, one activity per command")]
    public async Task Activity_spans_the_read()
    {
        var rig = Rig.Of();
        using var testSource = new ActivitySource("Neemle.OrmLite.Tests.Unit.Maintenance.Span");
        var stopped = new List<(object? Operation, IReadOnlyList<string> Journal)>();
        ActivityTraceId? trace = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Neemle.OrmLite" or "Neemle.OrmLite.Tests.Unit.Maintenance.Span",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == "orm.statement" && activity.TraceId == trace)
                    stopped.Add((activity.GetTagItem("orm.operation"), [.. rig.Journal.Entries]));
            },
        };
        ActivitySource.AddActivityListener(listener);
        using var root = testSource.StartActivity("root");
        Assert.NotNull(root);
        trace = root.TraceId;

        await rig.Maintenance.CheckpointAsync();

        var only = Assert.Single(stopped);
        Assert.Equal("Checkpoint", only.Operation);
        Assert.Contains("read", only.Journal);
    }

    [Fact(DisplayName = "a failing read is an Error-level event even when no statement level is set, and a successful" +
        " read is no event")]
    public async Task Read_failure_is_reported_at_statement_level_none()
    {
        var quiet = Rig.Of(statementLevel: OrmLogLevel.None);
        await quiet.Maintenance.CheckpointAsync();
        Assert.Empty(quiet.Sink.Statements);
        var failure = new MaintenanceUnexpectedResponseException(MaintenanceOperation.Checkpoint, "scripted");
        var rig = Rig.Of(j => new ScriptedProvider(j) { ReadFailure = failure }, OrmLogLevel.None);

        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() =>
            rig.Maintenance.CheckpointAsync());

        Assert.Same(failure, thrown);
        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Equal(OrmLogLevel.Error, statement.Level);
        Assert.Same(failure, statement.Error);
    }

    [Fact(DisplayName = "with every diagnostics level None nothing is reported, not even a failing read")]
    public async Task Read_failure_is_not_reported_when_no_level_is_set()
    {
        var failure = new MaintenanceUnexpectedResponseException(MaintenanceOperation.Checkpoint, "scripted");
        var rig = Rig.Of(j => new ScriptedProvider(j) { ReadFailure = failure }, OrmLogLevel.None,
            transactionReports: false);

        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() =>
            rig.Maintenance.CheckpointAsync());

        Assert.Same(failure, thrown);
        Assert.Empty(rig.Sink.Statements);
    }

    [Fact(DisplayName = "a source outside the library's gated data source runs the command with no event")]
    public async Task Ungated_source()
    {
        var journal = new Journal();
        var provider = new ScriptedProvider(journal);
        var source = new FakeSource("plain", journal);
        var maintenance = new OrmContext(source, provider).Maintenance;

        var result = await maintenance.CheckpointAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Equal(["gate", "open:plain", "execute:checkpoint", "read", "close", "dispose-connection",
            "gate-release"], journal.Entries);
    }

    [Fact(DisplayName = "a source outside the gated data source still reads the answer and disposes the reader")]
    public async Task Ungated_source_disposes_the_reader()
    {
        var journal = new Journal();
        var provider = new ScriptedProvider(journal);
        var source = new FakeSource("plain", journal);
        var maintenance = new OrmContext(source, provider).Maintenance;

        await maintenance.CheckpointAsync();

        Assert.Equal(1, journal.Count("read"));
        Assert.True(source.Commands[0].Reader!.IsClosed);
        Assert.True(source.Commands[0].IsDisposed);
    }

    [Fact(DisplayName = "ordinary gated commands forward results, cancellation and untagged diagnostics")]
    public async Task Ordinary_command_forwarding()
    {
        var rig = Rig.Of();
        await using var context = rig.Context;
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        using var lane = DbLane.Enter(DbLaneKind.Request);
        await using var write = context.DataSource.CreateCommand("ordinary write");
        await using var scalar = context.DataSource.CreateCommand("ordinary scalar");
        await using var read = context.DataSource.CreateCommand("ordinary reader");

        Assert.Equal(3, await write.ExecuteNonQueryAsync(token));
        Assert.Equal(17L, await scalar.ExecuteScalarAsync(token));
        await using (var reader = await read.ExecuteReaderAsync(token))
        {
            var inner = Assert.Single(rig.Request.Commands, command => command.CommandText == "ordinary reader");
            Assert.Same(inner.Reader, reader);
            Assert.False(await reader.ReadAsync(token));
        }

        Assert.All(rig.Request.Commands, command => Assert.Equal(token, command.ExecuteToken));
        Assert.Collection(rig.Sink.Statements,
            statement => AssertOrdinaryEvent(statement, "ordinary write", 3),
            statement => AssertOrdinaryEvent(statement, "ordinary scalar", null),
            statement => AssertOrdinaryEvent(statement, "ordinary reader", null));
    }

    private static void AssertOrdinaryEvent(StatementEvent statement, string text, int? affected)
    {
        Assert.Equal(text, statement.Text);
        Assert.Equal(affected, statement.RowsAffected);
        Assert.Null(statement.Operation);
        Assert.Null(statement.Error);
    }
}
