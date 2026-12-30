using System.Data.Common;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SqliteRules;

public sealed class SqliteDatabaseKeyNameTests
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ormlite-key-" + Guid.NewGuid().ToString("N"));

    private string At(string name) => Path.Combine(_root, name);

    private static string? Key(string source, string? dataDirectory = null) =>
        SqliteDatabaseKey.Of("Data Source=" + source, dataDirectory);

    [Fact(DisplayName = "different files keep different keys")]
    public void Different_files_keep_different_keys()
    {
        Assert.NotEqual(Key(At("one.db")), Key(At("two.db")));
        Assert.NotEqual(Key(At("one.db")), Key(At(Path.Combine("sub", "one.db"))));
    }

    [Fact(DisplayName = "the data directory macro, a relative name under it and the absolute path key alike")]
    public void The_data_directory_is_expanded()
    {
        var absolute = Key(At("a.db"));

        Assert.Equal(absolute, Key("|DataDirectory|a.db", _root));
        Assert.Equal(absolute, Key("a.db", _root));
        Assert.Equal(absolute, Key(At("a.db"), Path.Combine(_root, "elsewhere")));
        Assert.Equal(Key(At(Path.Combine("sub", "a.db"))), Key("|DataDirectory|" + Path.Combine("sub", "a.db"), _root));
    }

    [Fact(DisplayName = "without a data directory the macro is an ordinary name, as in Microsoft.Data.Sqlite")]
    public void Without_a_data_directory_the_macro_stays_literal()
    {
        Assert.Equal(Key(Path.GetFullPath("|DataDirectory|a.db")), Key("|DataDirectory|a.db"));
        Assert.NotEqual(Key(At("a.db")), Key("|DataDirectory|a.db"));
    }

    [Fact(DisplayName = "file: URIs in their usual spellings key as the path they name")]
    public void File_uris_key_as_their_path()
    {
        var path = At("uri target.db");
        var uri = new Uri(path);

        Assert.Equal(Key(path), Key(uri.AbsoluteUri));
        Assert.Equal(Key(path), Key(uri.AbsoluteUri + "?mode=rwc"));
        Assert.Equal(Key(path), Key(uri.AbsoluteUri + "?mode=rwc&cache=private#fragment"));
        Assert.Equal(Key(path), Key("file://localhost" + uri.AbsolutePath));
        Assert.Equal(Key(path), Key("file:" + uri.AbsolutePath));
        Assert.Equal(Key(path), Key(uri.AbsoluteUri, Path.Combine(_root, "elsewhere")));
    }

    [Theory(DisplayName = "file: URIs of in-memory databases key by name when shared, else not at all")]
    [InlineData("file:shared?mode=memory&cache=shared", "memory:shared")]
    [InlineData("file:shared?cache=shared&mode=memory", "memory:shared")]
    [InlineData("file::memory:?cache=shared", "memory::memory:")]
    [InlineData("file:private?mode=memory", null)]
    [InlineData("file::memory:", null)]
    [InlineData("file:", null)]
    [InlineData("file://remote/x/a.db", null)]
    public void Memory_and_unopenable_uris(string source, string? expected) =>
        Assert.Equal(expected, Key(source));

    [Fact(DisplayName = "in-memory and empty sources still have no gate key, a shared one keeps its name")]
    public void Memory_keys_are_unchanged()
    {
        Assert.Null(Key(":memory:", _root));
        Assert.Null(Key("x;Mode=Memory", _root));
        Assert.Null(SqliteDatabaseKey.Of("Data Source=", _root));
        Assert.Equal("memory:shared", Key("shared;Mode=Memory;Cache=Shared", _root));
    }

    [Theory(DisplayName = "an absolute, memory or empty file: URI is left exactly as given")]
    [InlineData("file:///tmp/x.db")]
    [InlineData("file:/tmp/x.db?mode=ro")]
    [InlineData("file:shared?mode=memory&cache=shared")]
    [InlineData("file::memory:?cache=shared")]
    [InlineData("file:")]
    public void Other_uris_are_not_rewritten(string uri)
    {
        var given = "Data Source=" + uri;

        Assert.Equal(given, SqliteDatabaseKey.Pin(given, null));
    }

    [Theory(DisplayName = "case folding lower-cases the path on a case-insensitive volume, else leaves it")]
    [InlineData(true, "/tmp/a/notes.db")]
    [InlineData(false, "/Tmp/A/Notes.DB")]
    public void Folding_follows_the_volume(bool insensitive, string expected)
    {
        Assert.Equal(expected, SqliteFileIdentity.Fold("/Tmp/A/Notes.DB", insensitive));
    }

    [Fact(DisplayName = "a NUL escape ends the path of a file: URI, as SQLite reads it")]
    public void A_nul_escape_ends_the_uri_path()
    {
        Assert.Equal(Key("file:a"), Key("file:a%00b.db"));
        Assert.Equal(Key("file:a"), Key("file:a%00b.db?mode=rwc"));
    }


    private static DbConnectionStringBuilder Parsed(string connectionString) =>
        new() { ConnectionString = connectionString };

    private static SqliteDataSource Source(string connectionString) =>
        new(connectionString, SqliteProvider.MinimumVersion);

    [Fact(DisplayName = "a data source fixes a relative name to an absolute path when created, others stay as given")]
    public void A_data_source_pins_its_path()
    {
        using var relative = Source("Data Source=pinned-rel.db;Pooling=False");
        using var memory = Source("Data Source=:memory:");
        using var uri = Source("Data Source=file:x?mode=memory&cache=shared");

        var pinned = Parsed(relative.ConnectionString);

        Assert.Equal(Path.GetFullPath("pinned-rel.db"), (string)pinned["Data Source"]);
        Assert.False(bool.Parse((string)pinned["Pooling"]));
        Assert.Equal("Data Source=:memory:", memory.ConnectionString);
        Assert.Equal("Data Source=file:x?mode=memory&cache=shared", uri.ConnectionString);
    }

    [Theory(DisplayName = "a relative file: URI is made absolute when the data source is created, tail kept")]
    [InlineData("file:uri-rel.db", "uri-rel.db", "")]
    [InlineData("file:uri-rel.db?mode=rwc#frag", "uri-rel.db", "?mode=rwc#frag")]
    [InlineData("file:a%23b.db", "a#b.db", "")]
    [InlineData("file:a%25b.db?cache=private", "a%b.db", "?cache=private")]
    public void A_relative_uri_is_pinned(string uri, string name, string tail)
    {
        using var source = Source("Data Source=" + uri);

        var pinned = (string)Parsed(source.ConnectionString)["Data Source"];

        Assert.StartsWith("file:", pinned, StringComparison.Ordinal);
        Assert.EndsWith(tail, pinned, StringComparison.Ordinal);
        Assert.Equal(Key(Path.GetFullPath(name)), Key(pinned));
    }

    [Fact(DisplayName = "the key of a data source is that of its pinned path, is stable and is absent for memory")]
    public void A_data_source_has_one_key()
    {
        using var relative = Source("Data Source=pinned-key.db");
        using var memory = Source("Data Source=:memory:");

        Assert.Equal(SqliteDatabaseKey.Of(relative.ConnectionString), SqliteDatabaseKey.Of(relative));
        Assert.Same(SqliteDatabaseKey.Of(relative), SqliteDatabaseKey.Of(relative));
        Assert.Null(SqliteDatabaseKey.Of(memory));
    }

    [Fact(DisplayName = "pinning expands the data directory macro into the absolute path")]
    public void Pinning_expands_the_macro()
    {
        var pinned = Parsed(SqliteDatabaseKey.Pin("Data Source=|DataDirectory|a.db", _root));

        Assert.Equal(At("a.db"), (string)pinned["Data Source"]);
    }
}
