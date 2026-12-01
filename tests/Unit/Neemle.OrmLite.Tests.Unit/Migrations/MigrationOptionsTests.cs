using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class MigrationOptionsTests
{
    [Fact(DisplayName = "a migration with no options is empty and reports no value in any unit")]
    public void None_is_empty()
    {
        Assert.True(MigrationOptions.None.IsEmpty);
        Assert.Null(MigrationOptions.None.LockMilliseconds);
        Assert.Null(MigrationOptions.None.StatementMilliseconds);
        Assert.Null(MigrationOptions.None.LockSeconds);
        Assert.Null(MigrationOptions.None.StatementSeconds);
        Assert.Same(MigrationOptions.None, MigrationOptions.None.Validated());
    }

    [Theory(DisplayName = "milliseconds are exact and the driver's whole seconds round up, never down to zero")]
    [InlineData(1, 1, 1)]
    [InlineData(1_000, 1_000, 1)]
    [InlineData(1_001, 1_001, 2)]
    [InlineData(2_500, 2_500, 3)]
    [InlineData(3_600_000, 3_600_000, 3_600)]
    public void Units_round_up(int milliseconds, int expectedMilliseconds, int expectedSeconds)
    {
        var span = TimeSpan.FromMilliseconds(milliseconds);
        var options = new MigrationOptions(span, span);

        Assert.False(options.IsEmpty);
        Assert.Equal(expectedMilliseconds, options.LockMilliseconds);
        Assert.Equal(expectedMilliseconds, options.StatementMilliseconds);
        Assert.Equal(expectedSeconds, options.LockSeconds);
        Assert.Equal(expectedSeconds, options.StatementSeconds);
    }

    [Fact(DisplayName = "a part of a millisecond rounds up to one millisecond and the longest value is int.MaxValue milliseconds")]
    public void Edges()
    {
        Assert.Equal(1, new MigrationOptions(TimeSpan.FromTicks(1)).LockMilliseconds);
        Assert.Equal(int.MaxValue, new MigrationOptions(MigrationOptions.Longest).LockMilliseconds);
        Assert.Equal(2_147_484, new MigrationOptions(MigrationOptions.Longest).LockSeconds);
    }

    [Fact(DisplayName = "either option alone makes the options non-empty")]
    public void Either_alone()
    {
        Assert.False(new MigrationOptions(LockTimeout: TimeSpan.FromSeconds(1)).IsEmpty);
        Assert.False(new MigrationOptions(StatementTimeout: TimeSpan.FromSeconds(1)).IsEmpty);
    }

    public static TheoryData<string, TimeSpan> Refused => new()
    {
        { "zero", TimeSpan.Zero },
        { "negative", TimeSpan.FromSeconds(-1) },
        { "one tick over the longest", MigrationOptions.Longest + TimeSpan.FromTicks(1) },
        { "a day beyond", TimeSpan.FromDays(40) },
    };

    [Theory(DisplayName = "the builder refuses zero, negative and unrepresentable values by name and keeps the options as they were")]
    [MemberData(nameof(Refused))]
    public void The_builder_refuses(string why, TimeSpan value)
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);

        var lockRefusal = Assert.Throws<ArgumentOutOfRangeException>(() => builder.LockTimeout(value));
        var statementRefusal = Assert.Throws<ArgumentOutOfRangeException>(() => builder.StatementTimeout(value));

        Assert.Equal("LockTimeout", lockRefusal.ParamName);
        Assert.Contains("LockTimeout", lockRefusal.Message, StringComparison.Ordinal);
        Assert.Equal("StatementTimeout", statementRefusal.ParamName);
        Assert.Contains("StatementTimeout", statementRefusal.Message, StringComparison.Ordinal);
        Assert.Contains(value.ToString(), lockRefusal.Message, StringComparison.Ordinal);
        Assert.True(builder.Options.IsEmpty, why);
    }

    [Fact(DisplayName = "Validated names the option and the migration, and passes a good value through")]
    public void Validated_names_the_migration()
    {
        var bad = new MigrationOptions(StatementTimeout: TimeSpan.Zero);

        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() => bad.Validated("0100_slow"));

        Assert.Equal("StatementTimeout", refusal.ParamName);
        Assert.Contains("migration 0100_slow", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was executed", refusal.Message, StringComparison.Ordinal);
        var badLock = new MigrationOptions(LockTimeout: TimeSpan.FromSeconds(-1));
        Assert.Equal("LockTimeout", Assert.Throws<ArgumentOutOfRangeException>(() => badLock.Validated()).ParamName);
        var good = new MigrationOptions(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3));
        Assert.Same(good, good.Validated("0100_slow"));
    }

    [Fact(DisplayName = "the builder records each option, a second call replaces the first, and neither adds an operation")]
    public void The_builder_records_options()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);

        var same = builder.LockTimeout(TimeSpan.FromSeconds(5)).StatementTimeout(TimeSpan.FromSeconds(30));

        Assert.Same(builder, same);
        Assert.Equal(TimeSpan.FromSeconds(5), builder.Options.LockTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), builder.Options.StatementTimeout);
        Assert.Empty(builder.Nodes);
        builder.LockTimeout(TimeSpan.FromSeconds(7));
        Assert.Equal(TimeSpan.FromSeconds(7), builder.Options.LockTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), builder.Options.StatementTimeout);
    }

    [Fact(DisplayName = "a new builder declares no options")]
    public void A_new_builder_is_empty() =>
        Assert.True(new MigrationBuilder(PostgresProvider.Instance).Options.IsEmpty);

    [Fact(DisplayName = "an explicit contribution carries the options it was given, refuses a bad one naming the version, and carries none by default")]
    public void Of_carries_options()
    {
        var options = new MigrationOptions(TimeSpan.FromSeconds(2));
        var plan = new Node[] { new RawSql(null, "SELECT 1") };

        var with = MigrationContribution.Of("0100_a", Reversibility.Irreversible, plan, options: options);
        var without = MigrationContribution.Of("0200_b", Reversibility.Irreversible, plan);
        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() => MigrationContribution.Of(
            "0300_c", Reversibility.Irreversible, plan, options: new MigrationOptions(TimeSpan.Zero)));

        Assert.Same(options, with.Plan!(PostgresProvider.Instance).Options);
        Assert.Same(plan, with.Plan!(PostgresProvider.Instance).Nodes);
        Assert.Null(without.Plan);
        Assert.Contains("migration 0300_c", refusal.Message, StringComparison.Ordinal);
    }

    internal sealed class Declared : Migration
    {
        public override void Up(MigrationBuilder builder) =>
            builder.LockTimeout(TimeSpan.FromSeconds(4)).StatementTimeout(TimeSpan.FromMilliseconds(1500))
                .CreateTable("things", t => t.Column("id", ColumnType.Uuid));
    }

    [Fact(DisplayName = "a generated contribution carries the options its Up declared, and the Down derived from it carries the same")]
    public void For_carries_the_options_of_up()
    {
        var contribution = MigrationContribution.For<Declared>("0100_declares", Reversibility.Reversible, overridesDown: true);

        var options = contribution.Plan!(PostgresProvider.Instance).Options;
        var down = new MigrationBuilder(PostgresProvider.Instance);
        contribution.Down!(down);

        Assert.Equal(new MigrationOptions(TimeSpan.FromSeconds(4), TimeSpan.FromMilliseconds(1500)), options);
        Assert.Equal(options, down.Options);
        Assert.IsType<DropTable>(Assert.Single(down.Nodes));
    }
}
