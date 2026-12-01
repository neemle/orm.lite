using Neemle.OrmLite.Tests.Integration.ConsumerBuild;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// Section 803 reviewer test (ORML-309 FULL round 1, T1, Size): a consumer's output holds no copy of the build-time
// dependency Neemle.CSharpComposer. Proposed by the cross-agent reviewer; placed with mechanical path and helper fixes only.
public sealed class DependencyFlowBuildTests
{
    private const string Plain = """
        [Table("plain")]
        public class Plain
        {
            [Key] public Guid Id { get; set; }
        }
        """;

    [SkippableFact(DisplayName = "S1 a consumer's output holds no copy of Neemle.CSharpComposer: a build-time dependency only")]
    public void Composer_runtime_is_not_copied_to_the_output()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.BuildWith(new(), Plain);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        var consumer = Path.GetDirectoryName(result.GeneratedDirectory)!;
        Assert.Empty(Directory.EnumerateFiles(consumer, "Neemle.CSharpComposer.dll", SearchOption.AllDirectories));
    }
}
