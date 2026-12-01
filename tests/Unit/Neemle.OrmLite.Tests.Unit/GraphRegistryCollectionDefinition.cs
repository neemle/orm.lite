using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

/// <summary>
/// The Unit test classes that run a graph read. A graph read holds a lease on the process-wide graph registry, and
/// loading a generated assembly registers its graph bindings, which the registry refuses while a lease is held
/// (ConflictingBinding). This collection runs alone, so no other class loads an assembly during a graph read. Every Unit
/// class that runs a graph read (ToGraph*, GraphRequest) joins it with [Collection("GraphRegistry")].
/// </summary>
[CollectionDefinition("GraphRegistry", DisableParallelization = true)]
public sealed class GraphRegistryCollectionDefinition { }
