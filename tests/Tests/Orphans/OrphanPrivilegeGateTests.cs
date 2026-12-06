using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;
using Xunit.Sdk;
using static Neemle.OrmLite.Tests.Orphans.ReplaceModel;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-511 (QA-1 of ORML-152): the privilege gate of the history-backed SoftDelete guard (superuser or
// pg_read_all_stats, and UPDATE/DELETE/TRUNCATE on the seven catalogs; ADR 9a181ca4 D3) had no PostgreSQL test.
// A role that cannot see other roles' sessions reads backend_xid and datid as NULL, so the in-flight check would find
// nothing and only the gate makes that role refuse. Two REAL LOGIN roles run the replacement on a QUIET database (no
// held writer: on PostgreSQL 19.0 an unprivileged role still sees another session's backend_xid, so a writer would
// let the in-flight check refuse and mask the gate): R1 has neither half, R2 has pg_read_all_stats only. Each must be
// refused with (UnverifiedEffects, RolledBack), leave the rows as seeded, and then the ADMIN replacement on the same
// database must commit, so the role is the only variable and the gate admits the superuser path. The gate's refusal
// code is shared by many sites, so R1 and R2 are read together with that control, not alone.
// Finding F511-1 (the planned third role R3, pg_read_all_stats absent but UPDATE on the seven catalogs held, cannot be
// built): a non-superuser cannot hold UPDATE on a system catalog. CI run 47653802558 showed GRANT UPDATE on the seven
// catalogs to a non-superuser raise no error while has_table_privilege(role, catalog, 'UPDATE') stayed false. The
// characterization test below pins that observation and the setting behind it (allow_system_table_mods is off,
// a postmaster-start setting): PostgreSQL masks the write bits of a system catalog for a role that is not a superuser.
// So the half "UPDATE/DELETE/TRUNCATE on the seven catalogs" is satisfiable only by a superuser, and the gate as
// written is passed only by a superuser, which the CI role is; no role can fail the visibility half alone.
// Written migration-neutral: public API (OrphanCollections.BeginAsync/ApplyAsync) and the test's own SQL, no
// PostgresOrphanDataLiterals constant. It lives in tests/Tests, not Integration, because OrphanSessionHarness and
// OrphanSoftScenario are internal to this project (recorded waiver of docs/development.md "add nothing to
// tests/Tests", as for the rest of the Orphans slice until ORML-331 moves it). Server-only: every case skips
// without ORMLITE_TEST_POSTGRES, and the class is listed in tests/skip-witness.txt. A role that cannot be created
// FAILS the test.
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

            // The control: the scenario is valid, and only the role differs.
            var control = await OrphanSoftScenario.ReplaceAsync(harness.A);
            await OrphanSoftScenario.AssertCommittedAsync(harness.A, control);
        }
        finally
        {
            await DropRoleAsync(harness, role, roleContext);
        }
    }

    // F511-1: the evidence that no non-superuser can hold UPDATE on the catalogs. The grant is recorded in each ACL and
    // raises no error, yet the privilege test is false, and the setting that would lift the mask is off. The catalog
    // ACLs are per database, so the reads run in database A, where the grants were made.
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
            var mods = await harness.A.CountAsync(
                "SELECT count(*) FROM pg_catalog.pg_settings WHERE name='allow_system_table_mods' AND setting='off'");
            Assert.Equal((Catalogs.Length, 0, 1), ((int)recorded, (int)held, (int)mods));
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

    // A real login as the role: the gate judges the SESSION user (is_superuser), so SET ROLE would test the wrong
    // identity.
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

    // The precondition, in the test's own SQL: the role really is what the case says, so a grant that never applied
    // fails here instead of letting the refusal below pass for the wrong reason.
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

    // The replacement as the role, the shape of OrphanSoftScenario.ReplaceAsync, which runs on the admin context only.
    private static async Task<OrphanResult> ReplaceAsRoleAsync(OrmContext context)
    {
        await using var scope = await OrphanCollections.BeginAsync(
            context, SoftChildren, Key(1), Options(OrphanMode.SoftDelete));
        Assert.Equal(OrphanSoftScenario.Original.Select(Key).OrderBy(k => k),
            scope.Observation.OriginalKeys.OrderBy(k => k));
        return await scope.ApplyAsync(new([Key(41)], OrphanPresentWrites<ReplaceSoftChild>.None));
    }

    // Also on failure: the role's connections end first, then its grants in database A, then the role itself, which is
    // cluster-wide and cannot be dropped while a database still holds a grant for it.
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
