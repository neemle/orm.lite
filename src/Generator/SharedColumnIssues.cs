using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using MemberIssue = Neemle.OrmLite.Generator.OrmGenerator.MemberIssue;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;
using static Neemle.OrmLite.Generator.SymbolFacts;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Two mapped properties of one table or view entity on one column. The generated descriptor would list the column
/// twice, and the generated module initializer of a table fails when the assembly loads, so the properties are
/// reported (ORMLITE023, one finding for each of them) and the build fails instead.
/// </summary>
internal static class SharedColumnIssues
{
    internal static void Add(INamedTypeSymbol type, IEnumerable<Prop> props, List<MemberIssue> issues)
    {
        var declared = PropertiesOf(type);
        foreach (var column in ColumnClashes.DuplicateColumns(props).Where(g => g.All(p => p.Embedded is null)))
            foreach (var prop in column)
            {
                var others = string.Join(", ", column.Where(p => p != prop).Select(p => "'" + p.Name + "'"));
                var symbol = declared.First(p => p.Name == prop.Name);
                // A property inherited from a base class that is another compilation's has a location this compilation
                // rejects, so the clash is placed at the entity then (the reporter falls back to it).
                var location = SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, type.ContainingAssembly)
                    ? LocationOf(symbol) : Location.None;
                issues.Add(new MemberIssue(prop.Name, Reason(prop, others), location));
            }
    }

    private static string Reason(Prop prop, string others) =>
        "its column '" + prop.Column + "' is also the column of " + others + " (names are compared ignoring case). "
        + "The generated code keeps one property for each column: the descriptor of a table or a view would list the "
        + "column twice, and a table then fails when the assembly loads. Give it its own column with [Column], or mark "
        + "one of them [NotAColumn]";
}
