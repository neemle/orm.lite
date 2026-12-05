using System.Text.RegularExpressions;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary>
/// ORML-359: the PostgreSQL foreign-key read is one catalogue literal, and the library's minimum PostgreSQL is 16,
/// so the literal may select only columns that exist there (pg_constraint.conenforced, for one, is PostgreSQL 18).
/// The guard is the text of the literal against an explicit list of the columns each catalogue alias may name; a
/// column that is not on the list fails it and must be argued onto the list. Engine-free.
/// </summary>
public sealed class PostgresCatalogueColumnsTests
{
    // The aliases the literal uses and the columns of the catalogue each may name, all present since PostgreSQL 16
    // or earlier.
    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["c"] = ["oid", "conname", "contype", "conrelid", "conkey", "confrelid", "confkey", "confupdtype",
            "confdeltype", "confmatchtype", "condeferrable", "condeferred", "convalidated", "conparentid",
            "connamespace", "conindid"],
        ["a"] = ["attname", "attrelid", "attnum"],
        ["t"] = ["oid", "relname", "relnamespace"],
        ["tn"] = ["oid", "nspname"],
        ["k"] = ["attnum", "ordinality"],
    };

    private static IEnumerable<string> Named(string literal) => Regex.Matches(literal, @"\b([a-z]+)\.([a-z_]+)\b")
        .Select(m => m.Groups[1].Value + "." + m.Groups[2].Value)
        .Where(n => Allowed.ContainsKey(n.Split('.')[0])).Distinct();

    private static IEnumerable<string> Unlisted(string literal) =>
        Named(literal).Where(n => !Allowed[n.Split('.')[0]].Contains(n.Split('.')[1]));

    [Fact(DisplayName = "ORML-359 the PostgreSQL foreign-key literal selects only columns that exist on PostgreSQL 16")]
    public void The_foreign_key_literal_names_only_old_columns()
    {
        Assert.Empty(Unlisted(PostgresSchemaDataLiterals.ForeignKeys));
        Assert.Contains("c.convalidated", Named(PostgresSchemaDataLiterals.ForeignKeys));
    }

    [Fact(DisplayName = "ORML-359 the guard names a column that is newer than PostgreSQL 16 (a planted conenforced)")]
    public void The_guard_catches_a_planted_new_column()
    {
        var planted = PostgresSchemaDataLiterals.ForeignKeys
            .Replace("c.convalidated,", "c.convalidated,c.conenforced,");

        Assert.Equal(["c.conenforced"], Unlisted(planted));
    }
}
