#nullable enable
using System.Linq;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed partial class MigrationBuilder
{
    public MigrationBuilder CreateIndexConcurrently(string name, string table, params string[] columns) =>
        Add(new CreateIndex(name, table, DdlLiterals.Columns(Needed(name, columns, nameof(columns)))) { Concurrently = true });

    public MigrationBuilder CreateUniqueIndexConcurrently(string name, string table, params string[] columns) =>
        Add(new CreateIndex(name, table, DdlLiterals.Columns(Needed(name, columns, nameof(columns))), true) { Concurrently = true });

    public MigrationBuilder CreateIndexConcurrently(string name, string table, params IndexTerm[] terms) =>
        Add(new CreateIndex(name, table, NodeList.Of(Needed(name, terms, nameof(terms)).Select(t => t.ToNode()))) { Concurrently = true });

    public MigrationBuilder CreateUniqueIndexConcurrently(string name, string table, params IndexTerm[] terms) =>
        Add(new CreateIndex(name, table, NodeList.Of(Needed(name, terms, nameof(terms)).Select(t => t.ToNode())), true) { Concurrently = true });
}
