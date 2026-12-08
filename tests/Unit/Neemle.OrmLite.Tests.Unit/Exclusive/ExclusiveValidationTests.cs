namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// AC-141-08: what AcquireExclusiveAsync refuses, and in which order, always before a connection opens or the gate is
// touched; and the neutral surface it adds.
public sealed class ExclusiveValidationTests
{
    private static async Task AssertUntouchedAsync(GateRig rig)
    {
        Assert.Equal(0, rig.Opens);
        Assert.Empty(rig.Log.Entries);
        var open = rig.DataSource.OpenConnectionAsync();
        Assert.True(open.IsCompleted, "the gate was raised by a refused acquisition");
        await (await open).DisposeAsync();
    }

    [Theory(DisplayName = "a timeout that is zero or negative throws ArgumentOutOfRangeException naming Timeout, with no" +
        " connection opened and the gate untouched")]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Timeout_must_be_positive(int milliseconds)
    {
        var rig = GateRig.Of();

        var thrown = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => rig.Maintenance
            .AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(milliseconds) }));

        Assert.Equal("Timeout", thrown.ParamName);
        await AssertUntouchedAsync(rig);
    }

    [Fact(DisplayName = "a provider that declares the capability None is refused with CapabilityNotSupportedException" +
        " before any connection opens")]
    public async Task Capability_none_is_refused()
    {
        var rig = GateRig.Of(capabilities: TestCapabilities.All(Support.Native)
            .With(Capability.ExclusiveMaintenance, Support.None));

        var thrown = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => rig.Maintenance.AcquireExclusiveAsync());

        Assert.Equal(Capability.ExclusiveMaintenance, thrown.Capability);
        Assert.Equal("AcquireExclusiveAsync", thrown.Node);
        Assert.Equal("gate-double", thrown.Provider);
        await AssertUntouchedAsync(rig);
    }

    [Fact(DisplayName = "a provider without the maintenance port is refused with CapabilityNotSupportedException before" +
        " any connection opens")]
    public async Task Portless_provider_is_refused()
    {
        var rig = Maintenance.Rig.Portless();

        var thrown = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => rig.Maintenance.AcquireExclusiveAsync());

        Assert.Equal(Capability.ExclusiveMaintenance, thrown.Capability);
        Assert.Empty(rig.Request.Connections);
        Assert.Empty(rig.Background.Connections);
        Assert.Empty(rig.Ops.Connections);
    }

    [Fact(DisplayName = "a context over a data source that is not the one OrmLite.OpenAsync composes is refused with" +
        " InvalidOperationException that names the cause and no connection text, before any connection opens")]
    public async Task Plain_data_source_is_refused()
    {
        var log = new GateLog();
        var plain = new GateSource("plain", log);
        var maintenance = new OrmContext(plain, new GateProvider(log)).Maintenance;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => maintenance.AcquireExclusiveAsync());

        Assert.Contains("AcquireExclusiveAsync", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("data source", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", thrown.Message, StringComparison.Ordinal);
        Assert.Equal(0, plain.Opens);
        Assert.Empty(log.Entries);
    }

    [Fact(DisplayName = "a token that is already cancelled throws OperationCanceledException with no connection opened" +
        " and the gate untouched")]
    public async Task Pre_cancelled_token()
    {
        var rig = GateRig.Of();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => rig.Maintenance.AcquireExclusiveAsync(ct: cancellation.Token));

        await AssertUntouchedAsync(rig);
    }

    [Fact(DisplayName = "the refusals come in a fixed order: timeout, capability, data source, then the token")]
    public async Task Refusal_order()
    {
        var log = new GateLog();
        var refusing = new GateProvider(log) { Capabilities = TestCapabilities.All(Support.Native)
            .With(Capability.ExclusiveMaintenance, Support.None) };
        var plain = new OrmContext(new GateSource("plain", log), refusing).Maintenance;
        var unsupported = GateRig.Of(capabilities: TestCapabilities.All(Support.Native)
            .With(Capability.ExclusiveMaintenance, Support.None)).Maintenance;
        var ungated = new OrmContext(new GateSource("plain", log), new GateProvider(log)).Maintenance;
        var supported = GateRig.Of().Maintenance;
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var bad = new ExclusiveRequest { Timeout = TimeSpan.Zero };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => plain.AcquireExclusiveAsync(bad, cancellation.Token));
        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => plain.AcquireExclusiveAsync(null, cancellation.Token));
        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => unsupported.AcquireExclusiveAsync(null, cancellation.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ungated.AcquireExclusiveAsync(null, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => supported.AcquireExclusiveAsync(null, cancellation.Token));
    }

    [Fact(DisplayName = "both providers declare the capability Native, and the operation tag of the enter and exit commands" +
        " is the member after IntegrityCheck")]
    public void Neutral_surface()
    {
        Assert.Equal(Support.Native, Sqlite.SqliteProvider.Instance.Capabilities.Of(Capability.ExclusiveMaintenance));
        Assert.Equal(Support.Native, Postgres.PostgresProvider.Instance.Capabilities.Of(Capability.ExclusiveMaintenance));
        Assert.Equal(6, (int)MaintenanceOperation.Exclusive);
        Assert.Equal(MaintenanceOperation.IntegrityCheck + 1, MaintenanceOperation.Exclusive);
        Assert.Contains("ExclusiveMaintenance", Enum.GetNames<Capability>());
    }

    [Fact(DisplayName = "the provider port's enter and exit commands default to null, so a provider that never overrides" +
        " them gets an in-process scope")]
    public void Port_defaults()
    {
        IMaintenanceProvider port = new Maintenance.BarePort();

        Assert.Null(port.RenderExclusiveEnter());
        Assert.Null(port.RenderExclusiveExit());
        Assert.Null(((ISqlProvider)new Maintenance.PortlessProvider()).DatabaseKeyOf(new GateSource("x", new GateLog())));
    }
}
