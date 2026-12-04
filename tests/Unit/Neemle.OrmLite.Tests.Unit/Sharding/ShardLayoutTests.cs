namespace Neemle.OrmLite.Tests.Unit.Sharding;

// ORML-133 AC-133-01 and AC-133-04: the layout is validated and copied before the provider is asked anything, and what
// the host changes afterwards reaches nothing that is open. The port is the one the test registers.
// The two classes share the one registered double of ShardFixtures, so they never run at the same time.
[Collection("ShardFake")]
public sealed class ShardLayoutTests
{
    private static (ShardFixtures.FakeFactory Factory, ShardFixtures.Journal Journal, ShardFixtures.FakeSlots Slots)
        Register() => ShardFixtures.Reset();

    private static Task<ShardedTable<ShardRow>> OpenAsync(ShardLayout layout) =>
        OrmLite.OpenShardedAsync(layout, ShardFixtures.Binding());

    private static async Task<ShardingRefusedException> RefusedAsync(ShardLayout layout) =>
        await Assert.ThrowsAsync<ShardingRefusedException>(() => OpenAsync(layout));

    [Fact(DisplayName = "a valid layout opens and the provider receives its frozen copy, slots in index order")]
    public async Task Valid_layout_is_frozen_in_index_order()
    {
        var (factory, _, _) = Register();
        var slots = ShardFixtures.Layout(3).Slots.Reverse().ToList();
        var layout = ShardFixtures.Layout(3) with { Slots = slots };

        await using var table = await OpenAsync(layout);

        Assert.Equal(3, table.SlotCount);
        Assert.Equal([0, 1, 2], factory.Admitted!.Locations.Select(l => l.Index));
        Assert.Equal(layout.SetId, factory.Admitted.SetId);
        Assert.Equal(1, factory.Admitted.RoutingVersion);
    }

    [Fact(DisplayName = "mutating the caller's slot list and options after opening changes nothing that is open")]
    public async Task Later_mutation_does_not_reroute()
    {
        var (factory, _, _) = Register();
        var slots = ShardFixtures.Layout(2).Slots.ToList();
        var layout = ShardFixtures.Layout(2) with { Slots = slots };
        await using var table = await OpenAsync(layout);
        var frozen = factory.Admitted!;

        slots[0].Location.Path = "/elsewhere/x.db";
        slots.Clear();

        Assert.Equal(2, table.SlotCount);
        Assert.Equal("/scratch/s0.db", frozen.Locations[0].Path);
        Assert.Equal(2, frozen.Count);
    }

    public static IEnumerable<object[]> Invalid() =>
    [
        [ShardFixtures.Layout(1)],
        [ShardFixtures.Layout(2) with { SetId = Guid.Empty }],
        [ShardFixtures.Layout(2) with { RoutingVersion = 0 }],
        [ShardFixtures.Layout(2) with { ApprovedDirectory = " " }],
        [ShardFixtures.Layout(2) with { Slots = [new ShardSlot(0, new OrmLiteOptions { Provider = "shard-fake" }),
            new ShardSlot(2, new OrmLiteOptions { Provider = "shard-fake" })] }],
        [ShardFixtures.Layout(2) with { Slots = [new ShardSlot(0, new OrmLiteOptions { Provider = "shard-fake" }),
            new ShardSlot(0, new OrmLiteOptions { Provider = "shard-fake" })] }],
        [ShardFixtures.Layout(2) with { Slots = [new ShardSlot(1, new OrmLiteOptions { Provider = "shard-fake" }),
            new ShardSlot(2, new OrmLiteOptions { Provider = "shard-fake" })] }],
    ];

    [Theory(DisplayName
        = "fewer than two slots, an empty set id or directory, version 0, a gap, a duplicate or a missing 0 is " +
            "InvalidLayout")]
    [MemberData(nameof(Invalid))]
    public async Task Invalid_layouts_refuse_before_the_provider(ShardLayout layout)
    {
        var (factory, _, _) = Register();

        var refusal = await RefusedAsync(layout);

        Assert.Equal(ShardingRefusalKind.InvalidLayout, refusal.Kind);
        Assert.Equal("layout", refusal.Stage);
        Assert.Null(factory.Admitted);
    }

    [Fact(DisplayName = "slots on two providers are InvalidLayout")]
    public async Task Mixed_providers_refuse()
    {
        Register();
        var layout = ShardFixtures.Layout(2);
        layout.Slots[1].Location.Provider = "sqlite";

        Assert.Equal(ShardingRefusalKind.InvalidLayout, (await RefusedAsync(layout)).Kind);
    }

    [Theory(DisplayName = "an option outside the location subset is refused by name and never echoed")]
    [InlineData("Host")]
    [InlineData("Password")]
    [InlineData("CommandTimeoutSeconds")]
    [InlineData("ReplicaConnectionString")]
    [InlineData("Pooling")]
    public async Task Non_location_options_are_refused_by_name(string option)
    {
        Register();
        var layout = ShardFixtures.Layout(2, tweak: o =>
        {
            switch (option)
            {
                case "Host": o.Host = "db.secret.example"; break;
                case "Password": o.Password = "hunter2-secret"; break;
                case "CommandTimeoutSeconds": o.CommandTimeoutSeconds = 77; break;
                case "ReplicaConnectionString": o.ReplicaConnectionString = "Host=replica-secret"; break;
                default: o.Pooling = true; break;
            }
        });

        var refusal = await RefusedAsync(layout);

        Assert.Equal(ShardingRefusalKind.InvalidLayout, refusal.Kind);
        Assert.Contains(option, refusal.Message);
        foreach (var secret in new[] { "secret", "hunter2", "77" }) Assert.DoesNotContain(secret, refusal.Message);
    }

    [Fact(DisplayName = "a provider without the sharding port is UnsupportedProvider before anything is opened")]
    public async Task Provider_without_the_port_is_refused()
    {
        ProviderRegistry.Register(Postgres.PostgresProviderFactory.Instance);
        var layout = ShardFixtures.Layout(2, provider: "postgres");

        var refusal = await RefusedAsync(layout);

        Assert.Equal(ShardingRefusalKind.UnsupportedProvider, refusal.Kind);
        Assert.Equal("provider", refusal.Stage);
    }

    [Fact(DisplayName = "the sharded table exposes exactly the four keyed operations, the migration and disposal")]
    public void Public_surface_is_closed()
    {
        var methods = typeof(ShardedTable<ShardRow>).GetMethods(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(m => m.Name).Order().ToList();

        Assert.Equal(
            ["DeleteAsync", "DisposeAsync", "GetAsync", "InsertAsync", "MigrateAsync", "UpdateAsync", "get_SlotCount"],
            methods);
        var properties = typeof(ShardedTable<ShardRow>).GetProperties(System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.Instance).Select(p => p.Name);
        Assert.Equal(["SlotCount"], properties);
    }
}
