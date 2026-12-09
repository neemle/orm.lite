using System.Collections;
using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// A context over the three lanes of fake sources, behind the library's gated data source with a recording sink
// (withSink: false attaches none; Sink then stays empty).
internal sealed class Rig
{
    private Rig(Journal journal, ISqlProvider provider, OrmLogLevel statementLevel = OrmLogLevel.Information,
        bool transactionReports = true, bool withSink = true)
    {
        Journal = journal;
        Provider = provider;
        Request = new FakeSource("request", journal);
        Background = new FakeSource("background", journal);
        Ops = new FakeSource("ops", journal) { ScopeTransactions = provider is ScriptedProvider { Scopes: true } };
        var factory = new RigFactory("rig-" + Guid.NewGuid().ToString("N"), this);
        ProviderRegistry.Register(factory);
        var options = new OrmLiteOptions { Provider = factory.Id };
        // No sink: every level stays None (the library refuses a level without a sink) and Sink stays empty.
        if (withSink) options.Diagnostics.Sink = Sink;
        if (withSink) options.Diagnostics.StatementLevel = statementLevel;
        // With every level None the library reports nothing at all, so a rig that asks for no statement reports keeps
        // the transaction reports on to keep the sink attached, unless it asks for the silent case.
        if (withSink && statementLevel == OrmLogLevel.None && transactionReports)
            options.Diagnostics.TransactionLevel = OrmLogLevel.Information;
        // The factory initializes nothing, so the public open completes synchronously.
        Context = OrmLite.OpenAsync(options).GetAwaiter().GetResult();
    }

    internal Journal Journal { get; }

    internal ISqlProvider Provider { get; }

    internal ScriptedProvider Scripted => (ScriptedProvider)Provider;

    internal FakeSource Request { get; }

    internal FakeSource Background { get; }

    internal FakeSource Ops { get; }

    internal RecordingSink Sink { get; } = new();

    internal OrmContext Context { get; }

    internal OrmMaintenance Maintenance => Context.Maintenance;

    internal IEnumerable<string> Executed => Journal.Entries.Where(e => e.StartsWith("execute:",
        StringComparison.Ordinal));

    internal static Rig Of(Func<Journal, ScriptedProvider>? provider = null,
        OrmLogLevel statementLevel = OrmLogLevel.Information, bool transactionReports = true, bool withSink = true)
    {
        var journal = new Journal();
        return new Rig(journal, provider?.Invoke(journal) ?? new ScriptedProvider(journal), statementLevel,
            transactionReports, withSink);
    }

    internal static Rig Portless() => new(new Journal(), new PortlessProvider());

    // Opens the rig's lanes through the library's public composition path (OrmLite.OpenAsync).
    private sealed class RigFactory(string id, Rig rig) : IProviderFactory
    {
        public string Id => id;

        public ISqlProvider CreateProvider(OrmLiteOptions options) => rig.Provider;

        public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => lane switch
        {
            DbLaneKind.Request => rig.Request,
            DbLaneKind.Background => rig.Background,
            _ => rig.Ops,
        };
    }
}
