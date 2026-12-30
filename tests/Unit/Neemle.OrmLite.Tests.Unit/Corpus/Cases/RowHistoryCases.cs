namespace Neemle.OrmLite.Tests.Corpus.Cases;

internal static class RowHistoryCases
{
    private const string G = "row-history";

    private static readonly ISqlProvider Pg = Neemle.OrmLite.Postgres.PostgresProvider.Instance;

    public static void Register(CorpusRun run)
    {
        var rec = run.Rec;
        var task = CorpusWorld.Soft<CorpusTask>();
        var item = CorpusWorld.Soft<CorpusPlatformItem>();
        var project = CorpusWorld.Soft<CorpusProject>();
        var noKey = CorpusWorld.Soft<CorpusNoKey>();

        rec.Text(G, "trash-union-default-filter", () => Union([task, item, project, noKey], new SoftTrashFilter()));
        rec.Text(G, "trash-union-including-platform", () => Union([task, item, project, noKey], new SoftTrashFilter(IncludePlatform: true)));
        rec.Text(G, "trash-union-one-entity-token", () => Union([task, item, project], new SoftTrashFilter(EntityToken: "corpus_task")));
        rec.Text(G, "trash-union-project-filter", () => Union([task, item, project], new SoftTrashFilter(ProjectId: CorpusWorld.RowA)));
        rec.Text(G, "trash-union-project-filter-including-platform", () => Union([task, item, project], new SoftTrashFilter(ProjectId: CorpusWorld.RowA, IncludePlatform: true)));
        rec.Text(G, "trash-union-token-and-project-filters", () => Union([task, project], new SoftTrashFilter("project", CorpusWorld.RowA, true)));
        rec.Text(G, "trash-union-nothing-matches", () => Union([task, item], new SoftTrashFilter(EntityToken: "nope")));
        rec.Text(G, "trash-union-no-entries", () => Union([], new SoftTrashFilter()));
        rec.Text(G, "trash-helpers", () => CorpusFormat.Lines(
        [
            "LabelMaxChars = " + SoftTrashRead.LabelMaxChars,
            "Quote(plain) = " + SoftTrashRead.Quote("corpus_tasks"),
            "ProjectColumnOf(task) = " + (SoftTrashRead.ProjectColumnOf(task) ?? "null"),
            "ProjectColumnOf(platform item) = " + (SoftTrashRead.ProjectColumnOf(item) ?? "null"),
            "ProjectColumnOf(project) = " + (SoftTrashRead.ProjectColumnOf(project) ?? "null"),
        ]));
        rec.Refusal(G, "trash-quote-not-an-identifier", () => SoftTrashRead.Quote("Bad Name"));
        rec.Refusal(G, "trash-union-label-not-an-identifier", () => SoftTrashRead.RenderUnionSql(Pg, [new BadTableEntry(task)], new SoftTrashFilter()));
    }

    private static string Union(IReadOnlyList<ISoftEntry> entries, SoftTrashFilter filter) =>
        (SoftTrashRead.RenderUnionSql(Pg, entries, filter) ?? "null") + "\n";

    private sealed class BadTableEntry(ISoftEntry inner) : ISoftEntry
    {
        public Type ClrType => inner.ClrType;
        public string Table => "Bad Table";
        public string EntityToken => inner.EntityToken;
        public string KeyColumn => inner.KeyColumn;
        public string SoftColumn => inner.SoftColumn;
        public string? TenantColumn => inner.TenantColumn;
        public bool Platform => inner.Platform;
        public string? LabelColumn => inner.LabelColumn;
        public IReadOnlyList<string> Owners => inner.Owners;
        public IReadOnlyList<string> Unversioned => inner.Unversioned;
        public IReadOnlyList<string> Pinned => inner.Pinned;
        public IReadOnlyList<string> StatusColumns => inner.StatusColumns;
        public string? TypeColumnOfOwner(string ownerColumn) => inner.TypeColumnOfOwner(ownerColumn);
        public string? JsonNameOfColumn(string column) => inner.JsonNameOfColumn(column);
        public string? ColumnOfJsonName(string jsonName) => inner.ColumnOfJsonName(jsonName);
        public TResult Accept<TResult>(ISoftEntryVisitor<TResult> visitor) => inner.Accept(visitor);
    }
}
