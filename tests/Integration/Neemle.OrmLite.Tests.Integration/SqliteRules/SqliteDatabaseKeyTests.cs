using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SqliteRules;

public sealed class SqliteDatabaseKeyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ormlite-key-" + Guid.NewGuid().ToString("N"));

    public SqliteDatabaseKeyTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string At(string name) => Path.Combine(_root, name);

    private static string? Key(string source, string? dataDirectory = null) =>
        SqliteDatabaseKey.Of("Data Source=" + source, dataDirectory);

    private bool VolumeIgnoresCase()
    {
        File.WriteAllText(At("probe.tmp"), "x");
        return File.Exists(At("PROBE.TMP"));
    }

    private static bool TryLink(string link, string target, bool directory)
    {
        try
        {
            if (directory) Directory.CreateSymbolicLink(link, target);
            else File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception refusal)
            when (refusal is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    [Theory(DisplayName = "two spellings that differ only in case share a key exactly where the volume ignores case")]
    [InlineData(true)]
    [InlineData(false)]
    public void Case_spellings_share_a_key_where_the_volume_ignores_case(bool exists)
    {
        var ignores = VolumeIgnoresCase();
        var lower = At("notes.db");
        var upper = At("NOTES.DB");
        if (exists)
        {
            File.WriteAllText(lower, "x");
            if (!ignores) File.WriteAllText(upper, "y");
        }

        Assert.Equal(ignores, Key(lower) == Key(upper));
    }

    [Fact(DisplayName = "a symlink to a database file, a chain of links and a relative-target link key as the file")]
    public void A_symlink_keys_as_its_target()
    {
        var real = At("real.db");
        File.WriteAllText(real, "x");
        var first = At("first.db");
        var second = At("second.db");
        if (!TryLink(first, real, false) || !TryLink(second, "first.db", false))
        {
            Assert.Equal(Key(real), Key(At(Path.Combine(".", "real.db"))));
            return;
        }

        Assert.Equal(Key(real), Key(first));
        Assert.Equal(Key(real), Key(second));
        Assert.NotEqual(Path.GetFullPath(first), Key(first));
    }

    [Fact(DisplayName = "a path under a symlinked directory keys as the path under the real directory")]
    public void A_symlinked_directory_keys_as_its_target()
    {
        var real = Directory.CreateDirectory(At("real")).FullName;
        var link = At("link");
        if (!TryLink(link, real, true))
        {
            Assert.Equal(Key(Path.Combine(real, "a.db")), Key(Path.Combine(real, ".", "a.db")));
            return;
        }

        Assert.Equal(Key(Path.Combine(real, "a.db")), Key(Path.Combine(link, "a.db")));
        File.WriteAllText(Path.Combine(real, "a.db"), "x");
        Assert.Equal(Key(Path.Combine(real, "a.db")), Key(Path.Combine(link, "a.db")));
    }

    [Fact(DisplayName = "a link to a missing file keys as the missing file, and a loop of links keys as written")]
    public void Dangling_and_looping_links_do_not_fail()
    {
        var missing = At("missing.db");
        var dangling = At("dangling.db");
        var loopA = At("a.lnk");
        var loopB = At("b.lnk");
        if (!TryLink(dangling, missing, false) || !TryLink(loopA, loopB, false) || !TryLink(loopB, loopA, false))
        {
            Assert.NotEqual(Key(missing), Key(At("other.db")));
            return;
        }

        Assert.Equal(Key(missing), Key(dangling));
        Assert.Equal(Path.GetFullPath(loopA), Key(loopA), ignoreCase: true);
    }

    [Fact(DisplayName = "a connection made by the data source opens the pinned absolute path, not the raw name")]
    public async Task A_connection_uses_the_pinned_path()
    {
        await using var relative = SqliteProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=pinned-conn.db" }, DbLaneKind.Request);
        await using var connection = relative.CreateConnection();

        Assert.Equal(Path.GetFullPath("pinned-conn.db"), connection.DataSource);
    }
}
