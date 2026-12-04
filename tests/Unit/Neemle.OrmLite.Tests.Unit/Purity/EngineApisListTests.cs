namespace Neemle.OrmLite.Tests.Unit.Purity;

// ORML-318 AC-G3.5, AC-G3.7: the content of tests/engine-apis.txt, the ONE list of engine APIs, is pinned. Each category of
// AD2 has its required entries, a builder or a connection-string parser is not listed (Unit may drive driver-facing parsing
// code), and deleting a category makes the pin fail (shown on a planted list).
public sealed class EngineApisListTests
{
    private const string Conn = "M:Microsoft.Data.Sqlite.SqliteConnection.";
    private const string Pg = "M:Npgsql.NpgsqlConnection.";
    private const string Factory = "CreateDataSource(Neemle.OrmLite.OrmLiteOptions,Neemle.OrmLite.DbLaneKind)";

    // category -> the entries that must stay
    internal static readonly IReadOnlyDictionary<string, string[]> Required = new Dictionary<string, string[]>
    {
        ["driver"] =
        [
            Conn + "#ctor(System.String)", Conn + "Open", "M:Microsoft.Data.Sqlite.SqliteCommand.#ctor",
            Pg + "#ctor(System.String)", Pg + "Open", Pg + "OpenAsync(System.Threading.CancellationToken)",
            "M:Npgsql.NpgsqlCommand.#ctor", "M:Npgsql.NpgsqlDataSource.Create(System.String)",
            "M:Npgsql.NpgsqlDataSource.OpenConnection",
        ],
        ["product-entry"] =
        [
            "M:Neemle.OrmLite.Sqlite.SqliteProviderFactory." + Factory,
            "M:Neemle.OrmLite.Postgres.PostgresProviderFactory." + Factory,
        ],
        ["process"] = ["M:System.Diagnostics.Process.Start(System.String)", "M:System.Diagnostics.Process.Start(System.Diagnostics.ProcessStartInfo)"],
        ["socket"] = ["T:System.Net.Sockets.Socket", "T:System.Net.Sockets.TcpClient", "T:System.Net.Http.HttpClient"],
        ["file"] =
        [
            "M:System.IO.File.WriteAllText(System.String,System.String)", "M:System.IO.File.WriteAllBytes(System.String,System.Byte[])",
            "M:System.IO.File.Delete(System.String)", "M:System.IO.Directory.CreateDirectory(System.String)",
            "M:System.IO.Directory.Delete(System.String,System.Boolean)",
        ],
        ["harness"] = ["T:Neemle.OrmLite.Tests.Integration.ConsumerBuild.ConsumerBuild"],
    };

    internal static IReadOnlyList<string> MissingCategories(string text)
    {
        var ids = EngineApis.Ids(text).ToHashSet(StringComparer.Ordinal);
        return Required.Where(c => c.Value.Any(id => !ids.Contains(id))).Select(c => c.Key).ToList();
    }

    // the member is judged, not its parameter types: NpgsqlDataSource.Create(NpgsqlConnectionStringBuilder) opens a data source
    internal static IReadOnlyList<string> Forbidden(string text) => EngineApis.Ids(text)
        .Where(id => id.Split('(')[0] is var member && new[] { "Builder", "Parse", "ConnectionString" }.Any(w => member.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();

    [Fact(DisplayName = "the engine list holds every required entry of every AD2 category")]
    public void Every_category_is_present() => Assert.Empty(MissingCategories(EngineApis.Text()));

    [Fact(DisplayName = "the engine list names no builder and no connection-string parser")]
    public void No_builder_or_parser_is_listed() => Assert.Empty(Forbidden(EngineApis.Text()));

    [Fact(DisplayName = "every entry of the engine list is one documentation id with a message")]
    public void Entries_are_well_formed()
    {
        var entries = EngineApis.Text().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal));
        foreach (var entry in entries)
        {
            var parts = entry.Split(';');
            Assert.True(parts.Length == 2 && parts[1].Length > 0 && (parts[0].StartsWith("M:", StringComparison.Ordinal) || parts[0].StartsWith("T:", StringComparison.Ordinal)), entry);
        }
    }

    [Theory(DisplayName = "deleting the entries of a category from the list fails the pin")]
    [InlineData("driver")]
    [InlineData("product-entry")]
    [InlineData("process")]
    [InlineData("socket")]
    [InlineData("file")]
    [InlineData("harness")]
    public void A_deleted_category_is_found(string category)
    {
        var drop = Required[category].ToHashSet(StringComparer.Ordinal);
        var planted = string.Join('\n', EngineApis.Text().Split('\n').Where(l => !drop.Contains(l.Split(';')[0].Trim())));
        Assert.Equal([category], MissingCategories(planted));
    }

    [Theory(DisplayName = "a builder or a connection-string parser added to the list fails the pin")]
    [InlineData("M:Npgsql.NpgsqlConnectionStringBuilder.#ctor;x")]
    [InlineData("M:Microsoft.Data.Sqlite.SqliteConnectionStringBuilder.#ctor(System.String);x")]
    [InlineData("M:Neemle.OrmLite.OrmLiteOptions.FromConnectionString(System.String,System.String);x")]
    [InlineData("M:Npgsql.NpgsqlDataSourceBuilder.Build;x")]
    public void A_builder_is_found(string entry) => Assert.Single(Forbidden(EngineApis.Text() + "\n" + entry));
}
