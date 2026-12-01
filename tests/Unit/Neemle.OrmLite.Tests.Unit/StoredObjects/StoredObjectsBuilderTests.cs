using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-288 on the Unit tier: the two typed drops as a public surface (AC1, AC2, AC4 classification) and their guards.
public sealed class StoredObjectsBuilderTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    [Fact(DisplayName = "DropTrigger(table, name, ifExists = true) and DropFunction(name, ifExists = true) are the whole surface and take no SQL text")]
    public void The_members_have_the_documented_shape()
    {
        var trigger = typeof(MigrationBuilder).GetMethod(nameof(MigrationBuilder.DropTrigger))!;
        var function = typeof(MigrationBuilder).GetMethod(nameof(MigrationBuilder.DropFunction))!;

        Assert.Equal(["table", "name", "ifExists"], trigger.GetParameters().Select(p => p.Name));
        Assert.Equal([typeof(string), typeof(string), typeof(bool)], trigger.GetParameters().Select(p => p.ParameterType));
        Assert.Equal(true, trigger.GetParameters()[2].DefaultValue);
        Assert.Equal(["name", "ifExists"], function.GetParameters().Select(p => p.Name));
        Assert.Equal(true, function.GetParameters()[1].DefaultValue);
        Assert.Equal(typeof(MigrationBuilder), trigger.ReturnType);
        Assert.Equal(typeof(MigrationBuilder), function.ReturnType);
        Assert.Single(typeof(MigrationBuilder).GetMethods(), m => m.Name == nameof(MigrationBuilder.DropTrigger));
        Assert.Single(typeof(MigrationBuilder).GetMethods(), m => m.Name == nameof(MigrationBuilder.DropFunction));
    }

    [Fact(DisplayName = "the builder records the nodes with the arguments, ifExists true by default and false when asked")]
    public void The_builder_records_the_nodes()
    {
        var builder = Builder().DropTrigger("orders", "tr_orders").DropTrigger("orders", "tr_two", false)
            .DropFunction("fn").DropFunction("fn_two", false);

        Assert.Equal(
            [new DropTrigger("orders", "tr_orders", true), new DropTrigger("orders", "tr_two", false),
                new DropFunction("fn", true), new DropFunction("fn_two", false)],
            builder.Nodes);
    }

    [Theory(DisplayName = "a null or empty table or name is refused with the parameter's name, and nothing is recorded")]
    [InlineData(null, "g", "table")]
    [InlineData("", "g", "table")]
    [InlineData("t", null, "name")]
    [InlineData("t", "", "name")]
    public void An_empty_name_is_refused(string? table, string? name, string parameter)
    {
        var builder = Builder();

        var refusal = Assert.IsAssignableFrom<ArgumentException>(Record.Exception(() => builder.DropTrigger(table!, name!)));
        Assert.Equal(parameter, refusal.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Theory(DisplayName = "DropFunction refuses a null or empty name with the parameter's name")]
    [InlineData(null)]
    [InlineData("")]
    public void An_empty_function_name_is_refused(string? name)
    {
        var builder = Builder();

        var refusal = Assert.IsAssignableFrom<ArgumentException>(Record.Exception(() => builder.DropFunction(name!)));
        Assert.Equal("name", refusal.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "the nodes are records that reach their own visitor overload, and only DropFunction asks for StoredFunction")]
    public void The_nodes_reach_their_visitor_and_declare_their_capability()
    {
        var proxy = DispatchProxy.Create<INodeVisitor, Spy>();
        var visitor = (Spy)(object)proxy;
        var trigger = new DropTrigger("t", "g");
        var function = new DropFunction("f");

        trigger.Accept(proxy);
        function.Accept(proxy);

        Assert.Equal(["DropTrigger", "DropFunction"], visitor.Seen);
        Assert.Equal(trigger with { }, trigger);
        Assert.NotEqual(trigger, trigger with { IfExists = false });
        Assert.Empty(trigger.Requires());
        Assert.Equal([Capability.StoredFunction], function.Requires());
        Assert.Empty(trigger.Children());
        Assert.Empty(function.Children());
    }

    [Fact(DisplayName = "both drops are Lossy with no inverse, so a migration holding one has no derived Down")]
    public void Both_are_lossy_without_an_inverse()
    {
        foreach (var node in new Node[] { new DropTrigger("t", "g"), new DropFunction("f") })
        {
            Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(node));
            Assert.Null(MigrationOps.Inverse(node));
            Assert.Null(MigrationOps.DeriveDown([new CreateTable("t", [], []), node]));
        }
    }

    [Fact(DisplayName = "a Reversible declaration holding a drop is flagged, and an Irreversible one is not")]
    public void The_audit_reads_both_directions()
    {
        var up = new Node[] { new CreateTable("t", [], []), new DropTrigger("t", "g") };

        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, MigrationOps.Audit(up, Reversibility.Reversible, false));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(up, Reversibility.Irreversible, false));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(up, Reversibility.Reversible, true));
    }

    [Fact(DisplayName = "the refusal exception carries the provider, the kind and the name and promises no uninstall operation")]
    public void The_exception_carries_its_parts()
    {
        var refusal = new LibraryOwnedObjectException("postgres", "trigger", "row_history_u");

        Assert.IsAssignableFrom<InvalidOperationException>(refusal);
        Assert.Equal("postgres", refusal.Provider);
        Assert.Equal("trigger", refusal.Kind);
        Assert.Equal("row_history_u", refusal.Name);
        Assert.Contains("'row_history_u'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("nothing was executed", refusal.Message, StringComparison.Ordinal);
    }

    public class Spy : DispatchProxy
    {
        public List<string> Seen { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Seen.Add(args![0]!.GetType().Name);
            return null;
        }
    }
}
