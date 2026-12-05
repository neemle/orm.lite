using System.Reflection;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// ORML-445 and ORML-413 (ADR 0abf08b0, AC2 of both): the audits' own measurement on real SQLite files (they used 2,000;
// 1,000 is above the registry's sweep minimum of 256 and half the time). One context per distinct file runs ANALYZE and
// one exclusive acquisition (both take the database gate and the writer gate), is disposed, and its file is deleted;
// the gate registries must then hold the live databases, not the 1,000 ever opened.
public sealed class SqliteGateRegistryBoundTests
{
    private const int Databases = 1000;

    // The Runtime grants no InternalsVisibleTo to this tier (a closed set), so the internal registry is read by
    // reflection.
    private static readonly Type Gate =
        typeof(OrmLite).Assembly.GetType("Neemle.OrmLite.DatabaseGate", throwOnError: true)!;

    private static int DatabaseGates() =>
        (int)Gate.GetProperty("RegistryCount", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    private static void Collect()
    {
        for (var round = 0; round < 3; round++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        Gate.GetMethod("SweepRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
        SqliteWriterGate.SweepGates();
    }

    private static async Task UseAndDropAsync(string directory, int index)
    {
        var file = Path.Combine(directory, "db-" + index + ".db");
        var context = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Pooling = false, Path = file });
        await context.Maintenance.AnalyzeAsync();
        await using (await context.Maintenance.AcquireExclusiveAsync()) { }
        await context.DisposeAsync();
        File.Delete(file);
        foreach (var side in Directory.EnumerateFiles(directory, "db-" + index + ".db-*")) File.Delete(side);
    }

    [Fact(DisplayName = "AC2 (ORML-445, ORML-413): 1,000 distinct SQLite files opened, used and disposed leave the"
        + " database gates and the writer gates bounded by the live databases, not by the files ever opened")]
    public async Task Gate_registries_follow_live_databases()
    {
        SqliteProviderFactory.Register();
        var directory = Path.Combine(Path.GetTempPath(), "it-gate-bound-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            for (var i = 0; i < Databases; i++) await UseAndDropAsync(directory, i);

            Collect();

            Assert.True(DatabaseGates() <= 256, "database gates retained: " + DatabaseGates());
            Assert.True(SqliteWriterGate.GateCount <= 256, "writer gates retained: " + SqliteWriterGate.GateCount);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
