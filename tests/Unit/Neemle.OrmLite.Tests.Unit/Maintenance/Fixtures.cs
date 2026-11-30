using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

internal static class Fixtures
{
    internal static EntityDescriptor Table(string name) => EntityDescriptor.Of("Fixture" + name, name, true);

    internal static IndexDescriptor Index(string name) => new(name, false, false, [], []);

    // Each public operation but the checkpoint (the checkpoint tests cover it), called with its default request and the
    // given token.
    internal static readonly (string Name, Func<OrmMaintenance, CancellationToken, Task> Call)[] Operations =
    [
        ("VacuumAsync", (m, ct) => m.VacuumAsync(null, ct)),
        ("AnalyzeAsync", (m, ct) => m.AnalyzeAsync(null, ct)),
        ("ReindexAsync", (m, ct) => m.ReindexAsync(null, ct)),
        ("CheckIntegrityAsync", (m, ct) => m.CheckIntegrityAsync(null, ct)),
    ];

    internal static TheoryData<string> OperationNames() => new(Operations.Select(o => o.Name));

    internal static Func<OrmMaintenance, CancellationToken, Task> Call(string name) =>
        Operations.Single(o => o.Name == name).Call;
}
