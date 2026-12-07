using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.FileIds;

// ORML-446 (AC2): every spelling of one real database file reaches one key through the function the gates all use,
// SqliteDatabaseKey.Of(DbDataSource): a path with dot segments, a relative path, a symbolic link, a |DataDirectory|
// name and a hard link. The keys are compared with each other, never with a literal path (the key of a hard link is the
// first name seen). An upper-case spelling is a spelling of the same file only on a case-insensitive file system,
// which the Linux runner does not have; the legacy key tests (SqliteDatabaseKeyTests) cover it where it holds. The
// tests of the DataDirectory collection set a process-wide value, so they run one at a time.
[Collection("DataDirectory")]
public sealed class SqliteDatabaseKeySpellingTests
{
    // Skipped, and reported as skipped, on a host without the Linux file-id read (the reason the runner shows).
    private const string LinuxOnly = "the hard-link facts need the Linux file-id read and the ln utility of the CI runner";

    private static string? KeyOf(string connectionString) =>
        SqliteDatabaseKey.Of(SqliteFactory.Instance.CreateDataSource(connectionString));

    [SkippableFact(DisplayName = "dot segments, a relative path, a symbolic link, a |DataDirectory| name and a hard link of " +
        "one file all give the key of the first name seen")]
    public async Task Every_spelling_of_one_file_gives_one_key()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), LinuxOnly);
        using var files = new SqliteFiles();
        var file = files.Path("one.db");
        await using (var create = new SqliteConnection("Data Source=" + file))
        {
            await create.OpenAsync();
            await SqliteFiles.ExecAsync(create, "CREATE TABLE t (x INTEGER)");
        }
        var symbolic = files.Path("symbolic.db");
        File.CreateSymbolicLink(symbolic, file);
        var hard = files.Path("hard.db");
        LinkOf(file, hard);
        var previous = AppDomain.CurrentDomain.GetData("DataDirectory");
        AppDomain.CurrentDomain.SetData("DataDirectory", files.Directory);
        try
        {
            var first = KeyOf("Data Source=" + file);

            Assert.NotNull(first);
            Assert.Equal(first, KeyOf("Data Source=" + Path.Combine(files.Directory, ".", "one.db")));
            Assert.Equal(first, KeyOf("Data Source=" + Path.GetRelativePath(Environment.CurrentDirectory, file)));
            Assert.Equal(first, KeyOf("Data Source=" + symbolic));
            Assert.Equal(first, KeyOf("Data Source=|DataDirectory|one.db"));
            Assert.Equal(first, KeyOf("Data Source=" + hard));
            Assert.Equal(first, KeyOf("Data Source=|DataDirectory|hard.db"));
        }
        finally
        {
            AppDomain.CurrentDomain.SetData("DataDirectory", previous);
        }
    }

    private static void LinkOf(string existing, string name)
    {
        using var ln = Process.Start(new ProcessStartInfo("ln", [existing, name]))!;
        ln.WaitForExit();
        Assert.Equal(0, ln.ExitCode);
    }
}
