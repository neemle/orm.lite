using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Neemle.OrmLite.Tests.Unit.RunStatement;
using Neemle.OrmLite.Tests.Unit.Visitors;

namespace Neemle.OrmLite.Tests.Unit.Sequences;

public sealed class NextValueRefusalTests
{
    [Fact(DisplayName = "ORML-607 a serializer with no spelling of its own for the draw refuses it by name")]
    public void A_serializer_without_the_draw_refuses_it_by_name()
    {
        var serializer = EmittedVisitor.Serializer();

        var refusal = Assert.Throws<NotSupportedException>(() => new NextValue("s", 1).Accept(serializer));

        Assert.StartsWith(
            "NextValue is not supported by " + EmittedVisitor.SerializerName, refusal.Message, StringComparison.Ordinal);
    }

    private static Func<Task> Draw(OpenTarget open, string name, int? count)
    {
        if (open.Unit is { } unit)
            return count is { } many ? () => unit.NextValuesAsync(name, many) : () => unit.NextValueAsync(name);
        return count is { } batch ? () => open.Context.NextValuesAsync(name, batch) : () => open.Context.NextValueAsync(name);
    }

    [Theory(DisplayName = "ORML-607 a count under one is refused before any command")]
    [InlineData("context", 0)]
    [InlineData("context", -1)]
    [InlineData("unit", 0)]
    [InlineData("unit", -1)]
    public async Task A_count_under_one_is_refused(string where, int count)
    {
        await using var open = await OpenTarget.OpenAsync(where);

        var refusal = Sync.Throws<ArgumentOutOfRangeException>(Draw(open, "s", count));

        Assert.Equal("count", refusal.ParamName);
        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-607 an empty or NUL-holding name is refused before any command")]
    [InlineData("context", "")]
    [InlineData("unit", "")]
    [InlineData("context", "a\0b")]
    [InlineData("unit", "a\0b")]
    public async Task A_defective_name_is_refused(string where, string name)
    {
        await using var open = await OpenTarget.OpenAsync(where);

        var refusal = Sync.Throws<ArgumentException>(Draw(open, name, null));

        Assert.Equal("sequence", refusal.ParamName);
        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-607 a name over the identifier limit is refused as a sequence name before any command")]
    [InlineData("context")]
    [InlineData("unit")]
    public async Task An_over_long_name_is_refused(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var name = new string('n', 64);

        var refusal = Sync.Throws<IdentifierTooLongException>(Draw(open, name, 2));

        Assert.Equal(("sequence", name, 64, 63), (refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-607 a context from ForReads refuses a draw before any command")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_replica_context_refuses(bool batch)
    {
        var primary = new StatementDatabase();
        var replica = new StatementDatabase();
        await using var context = new OrmContext(primary.Source(), PostgresProvider.Instance, [], replica.Source());
        var reads = context.ForReads();

        var refusal = Sync.Throws<InvalidOperationException>(
            batch ? () => reads.NextValuesAsync("s", 2) : () => reads.NextValueAsync("s"));

        Assert.StartsWith(batch ? "NextValuesAsync" : "NextValueAsync", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(primary.Commands);
        Assert.Empty(replica.Commands);
    }

    [Fact(DisplayName = "ORML-607 the node requires the Sequence capability and a provider without it refuses the draw by name")]
    public async Task The_node_requires_the_capability()
    {
        await using var open = await OpenTarget.OpenAsync("context", new SqliteOverDoubles(Support.None));

        var refusal = Sync.Throws<CapabilityNotSupportedException>(() => open.Context.NextValueAsync("s"));

        Assert.Equal(new[] { Capability.Sequence }, new NextValue("s", 1).Requires());
        Assert.Equal((nameof(NextValue), Capability.Sequence), (refusal.Node, refusal.Capability));
        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-607 the node is no statement of the typed run members, so a draw cannot come back as zero")]
    [InlineData("context")]
    [InlineData("unit")]
    public async Task The_typed_members_refuse_the_node(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);

        var refusal = Sync.Throws<ArgumentException>(() => open.Target.ScalarAsync<long>(new NextValue("s", 1)));

        Assert.Contains(nameof(NextValue), refusal.Message, StringComparison.Ordinal);
        Assert.Empty(open.Store.Commands);
    }

    [Fact(DisplayName = "ORML-607 the two sequence exceptions name the provider and the sequence")]
    public void The_exceptions_name_what_failed()
    {
        var unknown = new UnknownSequenceException("postgres", "s");
        var exhausted = new SequenceExhaustedException("sqlite", "t");

        Assert.Equal(("postgres", "s"), (unknown.Provider, unknown.Name));
        Assert.Equal("sequence 's' does not exist on provider 'postgres'.", unknown.Message);
        Assert.Equal(("sqlite", "t"), (exhausted.Provider, exhausted.Name));
        Assert.Equal("sequence 't' on provider 'sqlite' has no value left in its range.", exhausted.Message);
    }
}
