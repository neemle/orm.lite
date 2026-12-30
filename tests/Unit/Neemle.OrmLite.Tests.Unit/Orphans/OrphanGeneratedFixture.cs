using System.Reflection;
using Neemle.OrmLite.Tests.Orphans;
using Neemle.OrmLite.Tests.Unit.Mapping;

namespace Neemle.OrmLite.Tests.Unit.Orphans;

internal static class OrphanGeneratedFixture
{
    internal static readonly Lazy<Task<Assembly>> Compiled = new(() =>
        Task.FromResult(MappingGenerator.WithGlobal("", OrphanConsumerSource.Source).Load()));
}
