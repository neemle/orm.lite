using System.Reflection;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Migrations;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-379, group 3 (ADR ea3c74e4 v3, D11, D13): DeleteData is the (table, column, params values) member of the
// published package and the ONLY member of its name; the predicate form of ORML-284 is DeleteDataWhere, the name of its
// own node. The rows state what each name must do from the rules of the lossy classification, never from reading the
// Generator tables (exact-string, fail open).
public sealed class DeleteDataFamilyTests
{
    private static MethodInfo[] Public(string name) => FamilyFixture.Public(name);

    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    [Fact(DisplayName = "K1 exactly one public DeleteData (string table, string column, params object?[] values)," +
        " no priority")]
    public void K1_the_value_form_is_the_only_member_of_its_name()
    {
        var member = Assert.Single(Public("DeleteData"));
        var parameters = member.GetParameters();

        Assert.Equal([typeof(string), typeof(string), typeof(object[])], parameters.Select(p => p.ParameterType));
        Assert.Equal(["table", "column", "values"], parameters.Select(p => p.Name));
        Assert.True(parameters[2].IsDefined(typeof(ParamArrayAttribute), inherit: false));
        Assert.False(FamilyFixture.HasPriority(member));
    }

    [Fact(DisplayName = "K1 exactly one public DeleteDataWhere (string table, ColumnPredicate where), no priority")]
    public void K1_the_predicate_form_has_a_name_of_its_own()
    {
        var member = Assert.Single(Public("DeleteDataWhere"));

        Assert.Equal([typeof(string), typeof(ColumnPredicate)], FamilyFixture.ParameterTypes(member));
        Assert.Equal(["table", "where"], FamilyFixture.ParameterNames(member));
        Assert.Equal(typeof(MigrationBuilder), member.ReturnType);
        Assert.False(FamilyFixture.HasPriority(member));
    }

    [Fact(DisplayName = "K2 the value form converts to its explicit delegate and a name-only lookup of DeleteData" +
        " finds one method")]
    public void K2_delegate_and_name_only_lookup()
    {
        var builder = Builder();
        Func<string, string, object?[], MigrationBuilder> value = builder.DeleteData;

        Assert.True(
            value.Method.GetParameters()[2].IsDefined(typeof(ParamArrayAttribute), inherit: false),
            value.Method.ToString());
        var method = typeof(MigrationBuilder).GetMethod("DeleteData");
        Assert.NotNull(method);
        Assert.Equal([typeof(string), typeof(string), typeof(object[])], FamilyFixture.ParameterTypes(method!));
    }

    [Fact(DisplayName = "K4 DeleteData(\"t\", null) compiles (it is ambiguous while the predicate form shares the" +
        " name) and binds to the value form")]
    public void K4_an_untyped_null_second_argument_binds_to_the_value_form()
    {
        var errors = FamilyFixture.ErrorsFor("b.DeleteData(\"t\", null);");
        var builder = Builder();

        var refused = Assert.Throws<ArgumentException>(() => builder.DeleteData("t", (string)null!));

        Assert.True(errors.Length == 0, FamilyFixture.Joined(errors));
        Assert.Equal("values", refused.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Theory(DisplayName = "K3 a predicate delete, as a call or with named arguments, is lossy: a Reversible" +
        " declaration without Down is reported by that name")]
    [InlineData("b.DeleteDataWhere(\"t\", ColumnPredicate.Always());", "DeleteDataWhere")]
    [InlineData("b.DeleteDataWhere(table: \"t\", where: ColumnPredicate.Always());", "DeleteDataWhere")]
    [InlineData("b.DeleteData(\"t\", \"c\", 1);", "DeleteData")]
    [InlineData("b.DeleteData(table: \"t\", column: \"c\", values: [1]);", "DeleteData")]
    public void K3_a_delete_has_no_inverse(string statement, string member)
    {
        var found = Assert.Single(FamilyDiagnostics.ReversibilityFindings("Reversible", statement));

        Assert.Contains("no automatic inverse: " + member + ". Override Down", found, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "K5 neither name asks for a capability, as a call or as a method group: with every" +
        " capability None nothing is reported")]
    [InlineData("b.DeleteDataWhere(\"t\", ColumnPredicate.Always());")]
    [InlineData("Func<string, ColumnPredicate, MigrationBuilder> f = b.DeleteDataWhere;")]
    [InlineData("b.DeleteData(\"t\", \"c\", 1);")]
    [InlineData("Func<string, string, object?[], MigrationBuilder> f = b.DeleteData;")]
    public async Task K5_no_capability_is_asked_for(string statement)
    {
        Assert.Empty(await FamilyDiagnostics.CapabilityFindings(statement, none: null));
    }

    [Fact(DisplayName = "K5 the delete family of the builder is exactly the two names")]
    public void K5_the_family_census()
    {
        var names = typeof(MigrationBuilder).GetMethods()
            .Select(m => m.Name).Where(n => n.StartsWith("Delete", StringComparison.Ordinal))
            .Distinct().Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["DeleteData", "DeleteDataWhere"], names);
    }

    [Fact(DisplayName = "the refusals of the predicate form name the member the caller wrote")]
    public void The_refusals_name_the_member_called()
    {
        var builder = Builder();

        var table = Assert.Throws<ArgumentNullException>(
            () => builder.DeleteDataWhere(null!, ColumnPredicate.Always()));
        var filter = Assert.Throws<ArgumentNullException>(() => builder.DeleteDataWhere("t", (ColumnPredicate)null!));

        Assert.Contains("DeleteDataWhere", table.Message, StringComparison.Ordinal);
        Assert.Contains("DeleteDataWhere needs a filter", filter.Message, StringComparison.Ordinal);
        Assert.Empty(builder.Nodes);
    }
}
