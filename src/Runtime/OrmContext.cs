#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

    public sealed partial class OrmContext : IAsyncDisposable
    {
        private readonly IReadOnlyList<IAsyncDisposable> _owned;
        private readonly OrmContext? _reads;

        internal PolicyLifetime PolicyLifetime { get; } = new();

        public DbDataSource DataSource { get; }
        public ISqlProvider Provider { get; }
        internal static OrmContext Detached(ISqlProvider provider) => new(null!, provider, []);

        public OrmContext(DbDataSource dataSource, ISqlProvider provider)
            : this(dataSource, provider, [])
        {
        }

        internal OrmContext(DbDataSource dataSource, ISqlProvider provider, IReadOnlyList<IAsyncDisposable> owned,
            DbDataSource? replica = null)
        {
            DataSource = dataSource;
            Provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _owned = owned;
            if (replica is not null) _reads = new OrmContext(replica, provider, [], null) { ReadsOnly = true };
        }

        private OrmMaintenance? _maintenance;

        /// <summary>
        /// Explicit, database-neutral maintenance (checkpoint, VACUUM, ANALYZE, REINDEX, integrity check) of this
        /// context's database.
        /// One instance per context, created on first use. The context ForReads() returns refuses it: maintenance
        /// needs the primary database.
        /// </summary>
        public OrmMaintenance Maintenance
        {
            get
            {
                RequirePrimary(nameof(Maintenance));
                return LazyInitializer.EnsureInitialized(ref _maintenance, () => new OrmMaintenance(this));
            }
        }

        // True for the context ForReads() returns: its data source is the read replica, and it refuses every write,
        // DDL, migration, row lock and unit of work before any connection opens.
        internal bool ReadsOnly { get; private init; }

        // A context over the configured read replica, for plain queries that may read slightly stale data. This
        // context stays the primary: writes, locks, units of work and reads that must see a write go through it.
        public OrmContext ForReads() => ReadsOnly ? this : _reads ?? throw new InvalidOperationException(
            "ForReads() needs a read replica: set OrmLite:ReplicaConnectionString or OrmLiteOptions.ReplicaDataSource "
            + "before OrmLite.OpenAsync.");

        internal void RequirePrimary(string operation)
        {
            if (ReadsOnly) throw ReplicaRefusal(operation);
        }

        internal static InvalidOperationException ReplicaRefusal(string operation) => new(
            operation + " needs the primary database, and a context from ForReads() runs plain reads on the replica "
            + "only. Use the context ForReads() was called on.");

        public const int PingTimeoutSeconds = 2;

        public async Task<bool> PingAsync()
        {
            var ping = PingWithinTheDriversOwnDeadline();
            _ = ping.ContinueWith(static abandoned => _ = abandoned.Exception, TaskScheduler.Default);

            try
            {
                return await ping.WaitAsync(TimeSpan.FromSeconds(PingTimeoutSeconds));
            }
            catch
            {
                return false;
            }
        }

        public Task MigrateAsync(CancellationToken ct = default)
        {
            RequirePrimary(nameof(MigrateAsync));
            return MigrationRunner.RunAsync(DataSource, Provider, OrmMigrationRegistry.Collect(), ct);
        }

        public Task MigrateAsync(IEnumerable<MigrationContribution> contributions, CancellationToken ct = default)
        {
            RequirePrimary(nameof(MigrateAsync));
            return MigrationRunner.RunAsync(DataSource, Provider, contributions, ct);
        }

        public async ValueTask DisposeAsync()
        {
            var cleanup = new PolicyCleanupSteps();
            await cleanup.RunAsync(PolicyLifetime.CloseAsync);
            if (_reads is not null) await cleanup.RunAsync(() => _reads.DisposeAsync().AsTask());
            foreach (var owned in _owned) await cleanup.RunAsync(() => owned.DisposeAsync().AsTask());
            cleanup.ThrowIfFailed();
        }

        private string PingText() =>
            StatementCompiler.Compile(new Select([new IntLit(1)]), Provider, StatementKind.Read).Text;

        private async Task<bool> PingWithinTheDriversOwnDeadline()
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(PingTimeoutSeconds));
            await using var cmd = DataSource.CreateCommand(PingText());
            cmd.CommandTimeout = PingTimeoutSeconds;
            await cmd.ExecuteScalarAsync(deadline.Token);
            return true;
        }
    }
