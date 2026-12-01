using System.Reflection;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-287, the public surface of the table rename and the sequence pair: the builder members, the three nodes and the
// one rule that no member takes SQL text (CX4). Reflection only; what the members render is the rendering tests'.
public sealed class RenameAndSequenceSurfaceTests
{
    private static readonly string[] Identifiers = ["from", "to", "name", "From", "To", "Sequence"];

    private static ParameterInfo[] Parameters(string member) =>
        typeof(MigrationBuilder).GetMethod(member)!.GetParameters();

    [Fact(DisplayName = "MigrationBuilder.RenameTable takes the old and the new name and returns the builder")]
    public void RenameTable_has_its_shape()
    {
        var method = typeof(MigrationBuilder).GetMethod("RenameTable")!;

        Assert.Equal(typeof(MigrationBuilder), method.ReturnType);
        Assert.Equal([("from", typeof(string)), ("to", typeof(string))], Parameters("RenameTable").Select(p => (p.Name!, p.ParameterType)));
        Assert.All(Parameters("RenameTable"), p => Assert.False(p.HasDefaultValue));
    }

    [Fact(DisplayName = "MigrationBuilder.CreateSequence takes a name, start 1, increment 1 and ifNotExists true by default")]
    public void CreateSequence_has_its_shape()
    {
        var method = typeof(MigrationBuilder).GetMethod("CreateSequence")!;
        var parameters = Parameters("CreateSequence");

        Assert.Equal(typeof(MigrationBuilder), method.ReturnType);
        Assert.Equal(
            [("name", typeof(string)), ("start", typeof(long)), ("increment", typeof(long)), ("ifNotExists", typeof(bool))],
            parameters.Select(p => (p.Name!, p.ParameterType)));
        Assert.False(parameters[0].HasDefaultValue);
        Assert.Equal<object?[]>([1L, 1L, true], parameters.Skip(1).Select(p => p.DefaultValue).ToArray());
    }

    [Fact(DisplayName = "MigrationBuilder.DropSequence takes a name and ifExists true by default")]
    public void DropSequence_has_its_shape()
    {
        var method = typeof(MigrationBuilder).GetMethod("DropSequence")!;
        var parameters = Parameters("DropSequence");

        Assert.Equal(typeof(MigrationBuilder), method.ReturnType);
        Assert.Equal([("name", typeof(string)), ("ifExists", typeof(bool))], parameters.Select(p => (p.Name!, p.ParameterType)));
        Assert.False(parameters[0].HasDefaultValue);
        Assert.Equal(true, parameters[1].DefaultValue);
    }

    [Fact(DisplayName = "the members add the three nodes and nothing else, and chain")]
    public void The_members_record_their_node()
    {
        var builder = new MigrationBuilder(Postgres.PostgresProvider.Instance);

        var chained = builder.RenameTable("a", "b").CreateSequence("s", 10, 5, false).DropSequence("t", false);

        Assert.Same(builder, chained);
        Assert.Equal<Node[]>(
            [new RenameTable("a", "b"), new CreateSequence("s", 10, 5, false), new DropSequence("t", false)],
            [.. builder.Nodes]);
    }

    [Fact(DisplayName = "the nodes carry their documented defaults: the sequence pair guards by default, start and increment are 1")]
    public void The_nodes_have_their_defaults()
    {
        Assert.Equal(new CreateSequence("s", 1, 1, true), new CreateSequence("s"));
        Assert.Equal(new DropSequence("s", true), new DropSequence("s"));
        Assert.Equal(["From", "To"], typeof(RenameTable).GetConstructors().Single().GetParameters().Select(p => p.Name));
        Assert.Equal(
            ["Sequence", "Start", "Increment", "IfNotExists"],
            typeof(CreateSequence).GetConstructors().Single().GetParameters().Select(p => p.Name));
        Assert.Equal(["Sequence", "IfExists"], typeof(DropSequence).GetConstructors().Single().GetParameters().Select(p => p.Name));
    }

    [Fact(DisplayName = "no member and no node constructor of the three takes SQL text: every string parameter is an identifier")]
    public void No_parameter_takes_sql_text()
    {
        var parameters = new[] { "RenameTable", "CreateSequence", "DropSequence" }.SelectMany(Parameters)
            .Concat(new[] { typeof(RenameTable), typeof(CreateSequence), typeof(DropSequence) }
                .SelectMany(t => t.GetConstructors().Where(c => !c.GetParameters().Any(p => p.ParameterType == t)).SelectMany(c => c.GetParameters())))
            .Where(p => p.ParameterType == typeof(string));

        Assert.All(parameters, p => Assert.Contains(p.Name, Identifiers));
        Assert.Equal(2 + 1 + 1 + 2 + 1 + 1, parameters.Count());
    }

    [Fact(DisplayName = "the rename asks the provider for no capability")]
    public void The_rename_needs_nothing()
    {
        Assert.Empty(new RenameTable("a", "b").Requires());
    }
}
