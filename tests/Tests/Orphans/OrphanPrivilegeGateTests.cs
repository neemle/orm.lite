using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;
using Xunit.Sdk;
using static Neemle.OrmLite.Tests.Orphans.ReplaceModel;

namespace Neemle.OrmLite.Tests.Orphans;

[Collection("Graph")]
public sealed class OrphanPrivilegeGateTests
{
    private static readonly string[] Catalogs =
    [
        "pg_proc", "pg_language", "pg_namespace", "pg_class", "pg_type", "pg_operator", "pg_cast",
    ];

    private static readonly string[] Tables =
        ["orep_parents", "orep_children", "orep_pins", "orep_soft", "orep_strict", "row_history"];

    [SkippableTheory(DisplayName = "a role without the history guard's privileges is refused and nothing is written")]
    [InlineData("R1", false)]
    [InlineData("R2", true)]
    public async Task A_role_without_the_gate_privileges_is_refused(string label, bool stats)
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        var role = "ormlite_r511_" + Guid.NewGuid().ToString("N");
        var password = Guid.NewGuid().ToString("N");
        OrmContext? roleContext = null;
        try
        {
            await CreateRoleAsync(harness, role, password, stats, false);
            roleContext = await OpenAsRoleAsync(harness, role, password);
            await AssertRoleAsync(roleContext, role, stats, label);

            var refused = Assert.IsType<OrphanException>(
                await Record.ExceptionAsync(() => ReplaceAsRoleAsync(roleContext)));
            Assert.Equal((OrphanError.UnverifiedEffects, OrphanOutcome.RolledBack), (refused.Error, refused.Outcome));
            await OrphanSoftScenario.AssertUntouchedAsync(harness.A);

            var control = await OrphanSoftScenario.ReplaceAsync(harness.A);
            await OrphanSoftScenario.AssertCommittedAsync(harness.A, control);
        }
        finally
        {
            await DropRoleAsync(harness, role, roleContext);
        }
    }

    [SkippableFact(DisplayName = "a non-superuser granted UPDATE on the seven catalogs still does not hold it")]
    public async Task A_catalog_update_grant_to_a_non_superuser_is_masked()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        var role = "ormlite_r511_" + Guid.NewGuid().ToString("N");
        try
        {
            await CreateRoleAsync(harness, role, Guid.NewGuid().ToString("N"), false, true);
            var catalogs = "ARRAY[" + string.Join(",", Catalogs.Select(c => "'pg_catalog." + c + "'")) + "]";
            var recorded = await harness.A.CountAsync("SELECT count(*) FROM pg_catalog.pg_class WHERE oid = ANY("
                + catalogs + "::pg_catalog.regclass[]) AND pg_catalog.strpos(relacl::pg_catalog.text, "
                + SqlName.Literal(role + "=w/") + ") > 0");
            var held = await harness.A.CountAsync("SELECT count(*) FROM pg_catalog.unnest(" + catalogs + ") c WHERE "
                + "pg_catalog.has_table_privilege(" + SqlName.Literal(role) + ",c,'UPDATE')");
            Assert.Equal((Catalogs.Length, 0), ((int)recorded, (int)held));
        }
        finally
        {
            await DropRoleAsync(harness, role, null);
        }
    }

    private static async Task CreateRoleAsync(
        OrphanSessionHarness harness, string role, string password, bool stats, bool catalogs)
    {
        var name = SqlName.Quote(role);
        try
        {
            await using var connection = new NpgsqlConnection(harness.Server);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("CREATE ROLE " + name + " LOGIN NOSUPERUSER NOCREATEDB "
                + "NOCREATEROLE PASSWORD " + SqlName.Literal(password), connection);
            await command.ExecuteNonQueryAsync();
        }
        catch (PostgresException error)
        {
            throw new XunitException("CREATE ROLE failed (SQLSTATE " + error.SqlState + ": " + error.MessageText
                + "): the test server's role needs the CREATEROLE privilege or to be a superuser; fix the server "
                + "instead of skipping.");
        }
        var grants = new List<string>
        {
            "GRANT USAGE ON SCHEMA public TO " + name,
            "GRANT SELECT,INSERT,UPDATE,DELETE ON " + string.Join(",", Tables) + " TO " + name,
        };
        if (stats) grants.Add("GRANT pg_read_all_stats TO " + name);
        if (catalogs)
            grants.Add("GRANT UPDATE ON " + string.Join(",", Catalogs.Select(c => "pg_catalog." + c)) + " TO " + name);
        foreach (var grant in grants) await harness.A.ExecuteAsync(grant);
    }

    private static Task<OrmContext> OpenAsRoleAsync(OrphanSessionHarness harness, string role, string password) =>
        LegacyAdmission.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres",
            ConnectionString = new NpgsqlConnectionStringBuilder(harness.Server)
            {
                Username = role,
                Password = password,
                Database = harness.AName,
                Pooling = false,
                CommandTimeout = 10,
            }.ConnectionString,
            Pooling = false,
        });

    private static async Task AssertRoleAsync(OrmContext context, string role, bool stats, string label)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT current_user::pg_catalog.text, "
            + "pg_catalog.current_setting('is_superuser'), "
            + "pg_catalog.pg_has_role(current_user,'pg_read_all_stats','USAGE'), "
            + "(SELECT pg_catalog.bool_and(pg_catalog.has_table_privilege(c,'UPDATE')) FROM pg_catalog.unnest(ARRAY["
            + string.Join(",", Catalogs.Select(c => "'pg_catalog." + c + "'")) + "]) c)";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), label + ": the role precondition query returned no row.");
        Assert.Equal((role, "off", stats, false),
            (reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3)));
    }

    private static async Task<OrphanResult> ReplaceAsRoleAsync(OrmContext context)
    {
        await using var scope = await OrphanCollections.BeginAsync(
            context, SoftChildren, Key(1), Options(OrphanMode.SoftDelete));
        Assert.Equal(OrphanSoftScenario.Original.Select(Key).OrderBy(k => k),
            scope.Observation.OriginalKeys.OrderBy(k => k));
        return await scope.ApplyAsync(new([Key(41)], OrphanPresentWrites<ReplaceSoftChild>.None));
    }

    private static async Task DropRoleAsync(OrphanSessionHarness harness, string role, OrmContext? roleContext)
    {
        if (roleContext is not null) await roleContext.DisposeAsync();
        var name = SqlName.Quote(role);
        var exists = await harness.CountAsync(
            "SELECT count(*) FROM pg_catalog.pg_roles WHERE rolname=" + SqlName.Literal(role));
        if (exists == 0) return;
        await harness.A.ExecuteAsync("DROP OWNED BY " + name);
        await using var connection = new NpgsqlConnection(harness.Server);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("DROP ROLE " + name, connection);
        await command.ExecuteNonQueryAsync();
    }
}
