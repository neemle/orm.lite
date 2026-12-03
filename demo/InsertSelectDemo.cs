using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17x: fill a table from other tables, in a migration, with no SQL text and no entity class. InsertSelect names the
// target table and columns and a SelectSource: one table with an alias, inner and left joins on a condition, the terms to
// insert (a column, a function of columns, a literal, a new uuid per row), a filter and DISTINCT. It is one statement of the
// migration's unit, so a backfill runs in declared order and is rolled back with the rest of its migration. A left join keeps the
// person who has no team (the team name is NULL, and coalesce names it), DISTINCT inserts one row for two people who share a
// city, NewUuid gives every row its own id, a key on which a row already exists is skipped (the same migration body applied
// again as a later version adds nothing), and a table the library keeps for itself is refused by name before any statement
// runs. The count of rows is read from the table, and both providers print the same line.
internal static class InsertSelectDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var people = "ins_people_" + token;
        var teams = "ins_teams_" + token;
        var roster = "ins_roster_" + token;
        var cities = "ins_cities_" + token;
        var tags = "ins_tags_" + token;

        await db.MigrateAsync([MigrationContribution.Of(
            "9021_inssel_tables_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .CreateTable(teams, t => t.Column("id", ColumnType.Int64, false, true).Column("name", ColumnType.Text))
                .CreateTable(people, t => t
                    .Column("id", ColumnType.Int64, false, true)
                    .Column("name", ColumnType.Text)
                    .Column("city", ColumnType.Text)
                    .Column("team_id", ColumnType.Int64))
                .CreateTable(roster, t => t.Column("person_id", ColumnType.Int64, false, true).Column("label", ColumnType.Text))
                .CreateTable(cities, t => t.Column("city", ColumnType.Text))
                .CreateTable(tags, t => t.Column("n", ColumnType.Int64).Column("tag", ColumnType.Uuid))
                .InsertData(teams, ["id", "name"], [1L, "Core"], [2L, "Ops"])
                .InsertData(people, ["id", "name", "city", "team_id"],
                    [1L, "Ann", "Kyiv", 1L],
                    [2L, "Bob", "Kyiv", 2L],
                    [3L, "Cy", "Lviv", null],
                    [4L, "Di", "Oslo", 9L])
                .Nodes)]);

        // A backfill from a join: every person is kept, a person with no team (or an unknown one) gets the label "(no team)".
        var backfill = new MigrationBuilder(db.Provider).InsertSelect(
            roster, ["person_id", "label"],
            SelectSource.From(people, "p")
                .LeftJoin(teams, "t", ColumnPredicate.Equal(ColumnValue.Column("t", "id"), ColumnValue.Column("p", "team_id")))
                .Select(
                    ColumnValue.Column("p", "id"),
                    ColumnValue.Coalesce(ColumnValue.Column("t", "name"), ColumnValue.Text("(no team)"))),
            ["person_id"]).Nodes;
        await db.MigrateAsync([MigrationContribution.Of("9022_inssel_roster_" + token, Reversibility.Irreversible, backfill)]);
        var labels = await db.RowsAsync(
            new Select([new ColumnRef("person_id"), new ColumnRef("label")], new TableRef(roster), OrderBy: new OrderBy([new OrderTerm(new ColumnRef("person_id"), false)])),
            r => r.GetInt64(0) + ":" + r.GetString(1));

        // The same body as a later version: a key that exists is skipped, so nothing is added.
        await db.MigrateAsync([MigrationContribution.Of("9023_inssel_again_" + token, Reversibility.Irreversible, backfill)]);
        var again = await CountAsync(db, roster);

        // DISTINCT: two people share a city, so three distinct cities are inserted, not four.
        await db.MigrateAsync([MigrationContribution.Of(
            "9024_inssel_cities_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .InsertSelect(cities, ["city"], SelectSource.From(people, "p").Select(ColumnValue.Column("p", "city")).Distinct())
                .Nodes)]);
        var distinct = await CountAsync(db, cities);

        // A new uuid for every row, from a filter that keeps three of the four people.
        await db.MigrateAsync([MigrationContribution.Of(
            "9025_inssel_uuid_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .InsertSelect(tags, ["n", "tag"],
                    SelectSource.From(people, "p")
                        .Select(ColumnValue.Column("p", "id"), ColumnValue.NewUuid())
                        .Where(ColumnPredicate.Less(ColumnValue.Column("p", "id"), ColumnValue.Integer(4))))
                .Nodes)]);
        var tagValues = await db.RowsAsync(new Select([new ColumnRef("tag")], new TableRef(tags)), r => Convert.ToString(r.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
        var uuids = tagValues.Count == 3 && tagValues.Distinct(StringComparer.Ordinal).Count() == 3 && tagValues.All(v => v.Length == 36);

        // The same node run as a typed statement reports the rows it inserted.
        var inserted = await db.ExecuteAsync(new MigrationBuilder(db.Provider).InsertSelect(
            cities, ["city"], SelectSource.From(people, "p").Select(ColumnValue.Text("Bergen")).Where(ColumnPredicate.Equal(ColumnValue.Column("p", "id"), ColumnValue.Integer(1)))).Nodes[0]);

        // A table the library keeps for itself is refused by name before any statement of the migration runs.
        var owned = false;
        try
        {
            await db.MigrateAsync([MigrationContribution.Of(
                "9026_inssel_owned_" + token, Reversibility.Irreversible,
                new MigrationBuilder(db.Provider)
                    .InsertSelect("schema_migrations", ["version"], SelectSource.From(people, "p").Select(ColumnValue.Column("p", "name")))
                    .Nodes)]);
        }
        catch (LibraryOwnedObjectException refusal)
        {
            owned = refusal.Name == "schema_migrations";
        }

        // A source with no projection, and a count that does not match, are refused at the call by the name of the argument.
        var builder = new MigrationBuilder(db.Provider);
        var refused = Refused<ArgumentException>(() => builder.InsertSelect(roster, ["person_id"], SelectSource.From(people, "p")), "source")
            && Refused<ArgumentException>(() => builder.InsertSelect(roster, ["person_id", "label"], SelectSource.From(people, "p").Select(ColumnValue.Column("p", "id"))), "source")
            && builder.Nodes.Count == 0;

        var ok = labels.SequenceEqual(["1:Core", "2:Ops", "3:(no team)", "4:(no team)"])
            && again == 4 && distinct == 3 && uuids && inserted == 1 && owned && refused;
        Console.WriteLine(
            $"17x. insert from a select: a left join backfilled {labels.Count} rows and kept the {labels.Count(l => l.EndsWith("(no team)", StringComparison.Ordinal))} people with no team, "
            + $"the same body applied again added {again - labels.Count} rows, DISTINCT inserted {distinct} cities for four people, NewUuid gave {tagValues.Count} rows {tagValues.Distinct().Count()} different ids, "
            + $"the typed statement reported {inserted} inserted row; a library table refused {owned}, a source with no projection or a wrong count refused {refused}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static bool Refused<T>(Action call, string parameter) where T : ArgumentException
    {
        try
        {
            call();
            return false;
        }
        catch (T refusal)
        {
            return refusal.ParamName == parameter;
        }
    }

    private static async Task<long> CountAsync(OrmContext db, string table) =>
        (await db.RowsAsync(new Select([new IntLit(1)], new TableRef(table)), _ => 1L)).Count;
}
