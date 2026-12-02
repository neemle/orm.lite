using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// The generated descriptors of one single-table family fixture (the root R and its variants A and B), and the text of a
// keyed statement on each provider: what the write-shape tests of ORML-297 read the root's write marks off.
internal sealed class FamilyDescriptors
{
    private FamilyDescriptors(EntityDescriptor root, EntityDescriptor a, EntityDescriptor b)
    {
        Root = root;
        A = a;
        B = b;
    }

    internal EntityDescriptor Root { get; }

    internal EntityDescriptor A { get; }

    internal EntityDescriptor B { get; }

    internal IEnumerable<EntityDescriptor> All => [Root, A, B];

    internal static FamilyDescriptors Of(string source)
    {
        var run = MappingGenerator.Run(source);
        Assert.Empty(run.Diagnostics);
        var assembly = run.Load();
        return new FamilyDescriptors(new GeneratedApi(assembly, "R").Descriptor, new GeneratedApi(assembly, "A").Descriptor,
            new GeneratedApi(assembly, "B").Descriptor);
    }

    internal static Statement Compile(Node statement, string provider) => StatementCompiler.Compile(statement,
        provider == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance, StatementKind.Write);

    internal static string Text(Node statement, string provider) => Compile(statement, provider).Text;
}
