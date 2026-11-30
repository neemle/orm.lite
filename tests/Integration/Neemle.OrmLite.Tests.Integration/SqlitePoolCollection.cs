using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// Tests that clear or observe the process-wide Microsoft.Data.Sqlite pool run one at a time.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlitePoolCollection
{
    public const string Name = "sqlite pool";
}
