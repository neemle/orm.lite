namespace Neemle.OrmLite.Tests.Corpus;

public static partial class CorpusCatalog
{
    // A generated C# source (its golden is named after the generator's hint, `*.g.cs`) is judged as code: Composer
    // promises equivalent code, not the same bytes. Every other entry (SQL, diagnostics, dumps) stays compared as text.
    public static bool IsGeneratedSource(CorpusEntry entry) => entry.Name.EndsWith(".g.cs", StringComparison.Ordinal);
}
