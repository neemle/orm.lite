using Xunit;

namespace Neemle.OrmLite.Tests;

// The collection of the tests that change process-wide state (the migration registry, environment variables): they never run
// in parallel with one another. It moved out of MigrateAsyncTests.cs because tests of other folders join it (ORML-324).
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessStateCollection
{
    public const string Name = "OrmLiteProcessState";
}
