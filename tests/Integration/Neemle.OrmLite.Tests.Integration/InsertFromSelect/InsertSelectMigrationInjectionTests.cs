// Origin (803 provenance): (ORML-285, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.InsertFromSelect;

public sealed class InsertSelectMigrationInjectionTests
{
    [SkippableFact]
    public async Task An_alias_cannot_delete_migration_history()
    {
        await using var db = await Sel.SeedAsync("sqlite");

        await db.RunAsync(
            "9001_alias_seed",
            b => b.CreateTable(
                "alias_probe",
                t => t.Column("id", ColumnType.Int64)));

        var before = await db.CountAsync("schema_migrations");
        Assert.True(before > 0);

        var attack = new InsertSelect(
            "sel_tgt",
            [new ColumnRef("id")],
            new Select(
                [new IntLit(1)],
                new TableRef(
                    "sel_src",
                    "s; DELETE FROM \"schema_migrations\"; --")));

        var error = await Record.ExceptionAsync(
            () => db.ApplyAsync(attack));

        Assert.Equal(
            before,
            await db.CountAsync("schema_migrations"));
        Assert.IsType<ArgumentException>(error);
    }
}
