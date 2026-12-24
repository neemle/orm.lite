using Neemle.OrmLite.Tests.Integration.ConsumerBuild;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

public sealed class RowHistoryModeBuildTests
{
    private const string Orm = ", History = RowHistoryMode.Orm";

    private const string Undefined = ", History = (RowHistoryMode)7";

    private static string Entity(string history = "") =>
        "[Table(\"docs\")]\n[/*@*/SoftDelete(Tenant = SoftDeleteAttribute.Platform" + history + ")]\n"
        + "public class Doc\n{\n    [Key] public Guid Id { get; set; }\n\n    public DateTime? DeletedAt { get; set; }\n}\n";

    private static string EntityWithoutMark(string history = "") => Entity(history).Replace("/*@*/", "");

    private static ConsumerBuild.Setup Property(string value) => new($"<OrmLiteRowHistory>{value}</OrmLiteRowHistory>");

    [SkippableFact(DisplayName = "ORML-175 AC4 the property reaches the compiler's configuration file as the project wrote it")]
    public void The_property_is_compiler_visible()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.BuildWith(Property("Off"), EntityWithoutMark(), null, "Sqlite");

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Equal(
            ["build_property.OrmLiteRowHistory = Off"],
            ConfigFiles(result).SelectMany(File.ReadAllLines)
                .Where(l => l.StartsWith("build_property.OrmLiteRowHistory", StringComparison.Ordinal)).ToList());
    }

    [SkippableTheory(DisplayName = "ORML-175 AC1 F6 a value that is none of the two names fails with ORMLITE064 before the configuration file is written, and shows at most its first 64 characters with every character outside letters, digits, '_', '.' and ',' as '?'")]
    [InlineData("bogus", "bogus")]
    [InlineData("2", "2")]
    [InlineData("Trigger;bogus", "Trigger?bogus")]
    [InlineData("Off,Orm", "Off,Orm")]
    [InlineData("Trigger'Evil", "Trigger?Evil")]
    [InlineData("Trigger$Evil", "Trigger?Evil")]
    [InlineData("Trigger@(Compile)", "Trigger??Compile?")]
    [InlineData("Trigger%250Abuild_property.OrmLiteProviders%2520=%2520injected%250A", "Trigger?0Abuild_property.OrmLiteProviders?20??20injected?0A")]
    [InlineData("Trigger%0Abuild_property.OrmLiteProviders=injected", "Trigger?build_property.OrmLiteProviders?injected")]
    [InlineData("Trigger Off", "Trigger?Off")]
    public void A_malformed_value_fails(string value, string shown) => AssertMalformed(Property(value), shown);

    [SkippableFact(DisplayName = "ORML-175 F6 a control character or an escaped line break that arrives as a global property fails with ORMLITE064 and writes no configuration file")]
    public void A_global_property_with_a_control_character_fails() =>
        AssertMalformed(new("", "OrmLiteRowHistory=Trigger%01Evil"), "Trigger?Evil");

    [SkippableFact(DisplayName = "ORML-175 F6 the message shows the first 64 characters and no more")]
    public void The_shown_form_is_cut_at_64_characters()
    {
        var value = string.Concat(Enumerable.Repeat("Trigger;", 12));

        AssertMalformed(Property(value), string.Concat(Enumerable.Repeat("Trigger?", 8)));
    }

    [SkippableTheory(DisplayName = "ORML-175 F6 a malformed value that reaches the compiler through a global analyzer config file, past the package's build target, is refused by the generator with the same ORMLITE064 and the same shown form")]
    [InlineData("bogus", "bogus")]
    [InlineData("A_b.c,d0Z-x y", "A_b.c,d0Z?x?y")]
    [InlineData("BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB", "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB")]
    public void A_malformed_value_past_the_target_is_refused_by_the_generator(string value, string shown)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var body = "<Target Name=\"DirectRowHistory\" BeforeTargets=\"GenerateMSBuildEditorConfigFileCore;CoreCompile\">"
            + "<WriteLinesToFile File=\"$(MSBuildProjectDirectory)/direct.globalconfig\" Lines=\"is_global = true;global_level = 900;"
            + "build_property.OrmLiteRowHistory = " + value + "\" Overwrite=\"true\" />"
            + "<ItemGroup><EditorConfigFiles Include=\"$(MSBuildProjectDirectory)/direct.globalconfig\" /></ItemGroup></Target>";

        var result = ConsumerBuild.BuildWith(new ConsumerBuild.Setup { Body = body }, EntityWithoutMark(), null, "Sqlite");

        Assert.True(result.ExitCode != 0, "the consumer build succeeded:\n" + result.Output);
        Assert.Equal(["ORMLITE064", "ORMLITE067"], result.OrmLiteIds);
        Assert.False(result.AssemblyWritten, "the refused consumer build wrote its assembly");
        var line = result.Output.Split('\n').First(l => l.Contains("error ORMLITE064:", StringComparison.Ordinal));
        Assert.Contains("build property is '" + shown + "', which is not", line, StringComparison.Ordinal);
    }

    [SkippableTheory(DisplayName = "ORML-175 AC1 5 an entity that resolves to Orm builds and reports no history diagnostic")]
    [InlineData(null, Orm, "Orm")]
    [InlineData("Orm", "", "Orm")]
    [InlineData("Off", Orm, "Orm")]
    public void Orm_builds(string? property, string history, string mode)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var setup = property is null ? new ConsumerBuild.Setup() : Property(property);

        var result = ConsumerBuild.BuildWith(setup, Entity(history), null, "Sqlite");

        Assert.True(result.ExitCode == 0, "the consumer build of mode " + mode + " failed:\n" + result.Output);
        Assert.Empty(result.OrmLiteIds);
    }

    [SkippableFact(DisplayName = "ORML-175 F6 a malformed property stops the build before the compiler runs, so an entity that names Orm is not reported beside it")]
    public void A_malformed_property_stops_the_build_before_the_generator()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.BuildWith(Property("bogus"), EntityWithoutMark(Orm), null, "Sqlite");

        Assert.True(result.ExitCode != 0, "the consumer build succeeded:\n" + result.Output);
        Assert.Equal(["ORMLITE064"], result.OrmLiteIds);
        Assert.False(result.AssemblyWritten, "the refused consumer build wrote its assembly");
    }

    [SkippableTheory(DisplayName = "ORML-175 AC1 5 an attribute value that is no RowHistoryMode constant fails with ORMLITE065 at its [SoftDelete], once")]
    [InlineData(null)]
    [InlineData("Off")]
    public void An_undefined_constant_is_refused(string? property)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var setup = property is null ? new ConsumerBuild.Setup() : Property(property);

        ConsumerBuild.BuildWith(setup, Entity(Undefined), null, "Sqlite")
            .AssertRefused("ORMLITE065", "declares History = 7");
    }

    private static void AssertMalformed(ConsumerBuild.Setup setup, string shown)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.BuildWith(setup, EntityWithoutMark(), null, "Sqlite");

        Assert.True(result.ExitCode != 0, "the consumer build succeeded:\n" + result.Output);
        Assert.Equal(["ORMLITE064"], result.OrmLiteIds);
        Assert.False(result.AssemblyWritten, "the refused consumer build wrote its assembly");
        var line = result.Output.Split('\n').First(l => l.Contains("error ORMLITE064:", StringComparison.Ordinal));
        Assert.Contains(": " + shown + " [", line, StringComparison.Ordinal);
        Assert.DoesNotContain("%", line, StringComparison.Ordinal);
        Assert.Empty(ConfigFiles(result));
    }

    private static IEnumerable<string> ConfigFiles(ConsumerBuild.Result result) => Directory.EnumerateFiles(
        Path.GetDirectoryName(result.GeneratedDirectory)!, "*.GeneratedMSBuildEditorConfig.editorconfig",
        SearchOption.AllDirectories);
}
