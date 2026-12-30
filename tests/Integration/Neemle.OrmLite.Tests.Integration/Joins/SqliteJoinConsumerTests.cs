using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Joins;

[Collection("Graph")]
[ForgetsFixtureMigrations]
public sealed class SqliteJoinConsumerTests
{
    [Fact(DisplayName = "[UC-008][AC-114-07] an SDK-compiled consumer reads its joined columns from a real SQLite file")]
    public async Task An_sdk_compiled_consumer_reads_its_joined_columns()
    {
        var directory = Directory.CreateTempSubdirectory("it-join-consumer-").FullName;
        try
        {
            var assembly = await SdkFixtureCompiler.CompileFixture(JoinSdkConsumer.Source, "JoinSdkConsumer");
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            SqliteProviderFactory.Register();
            await using var database = await IntegrationAdmission.OpenAsync(new OrmLiteOptions
            {
                Provider = "sqlite", Pooling = false,
                ConnectionString = new SqliteConnectionStringBuilder
                    { DataSource = Path.Combine(directory, "consumer.db"), Pooling = false }.ConnectionString,
            });
            var run = assembly.GetType("Read", throwOnError: true)!.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)!;

            var rows = await (Task<object?[][]>)run.Invoke(null, [database])!;

            var full = Guid.Parse("00000001-0000-0000-0000-000000000000");
            var empty = Guid.Parse("00000002-0000-0000-0000-000000000000");
            var edited = new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            Assert.Equal(2, rows.Length);
            Assert.Equal(new object?[]
                { full, "Row Alpha", "row note", true, 42, 9000000000L, edited, "row alpha", full, "row label" }, rows[0]);
            Assert.Equal(new object?[]
                { empty, "Row Beta", null, false, 43, 0L, null, "row beta", empty, null }, rows[1]);
            Assert.Equal(DateTimeKind.Utc, Assert.IsType<DateTime>(rows[0][6]).Kind);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
