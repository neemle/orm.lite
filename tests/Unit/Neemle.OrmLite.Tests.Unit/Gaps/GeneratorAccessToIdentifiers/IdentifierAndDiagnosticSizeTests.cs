using System;
using System.Linq;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

public sealed class IdentifierAndDiagnosticSizeTests
{
    [Theory]
    [InlineData("abcdefghijklmnopqrstu", "tag_id")]
    [InlineData("post_id", "abcdefghijklmnopqrstu")]
    public void Generated_join_columns_obey_the_provider_byte_limit(
        string sourceColumn,
        string targetColumn)
    {
        var source = Slice.Usings + $$"""
            [Table("posts")]
            public class Post
            {
                public System.Guid Id { get; set; }

                [ManyToMany("post_tags", "{{sourceColumn}}", "{{targetColumn}}")]
                public System.Collections.Generic.List<Tag> Tags
                    { get; set; } = new();
            }

            [Table("tags")]
            public class Tag
            {
                public System.Guid Id { get; set; }
            }
            """;

        var run = Slice.Generate(
            Slice.Compilation(source),
            [
                Slice.Text(
                    "ormlite.capabilities.tight.txt",
                    Slice.Levels() + "MaxIdentifierBytes=20\n"),
            ],
            [("OrmLiteProviders", "tight")]);

        Assert.Contains(run.Diagnostics, diagnostic =>
            diagnostic.Contains(
                "ORMLITE034", StringComparison.Ordinal)
            && diagnostic.Contains(
                "abcdefghijklmnopqrstu", StringComparison.Ordinal)
            && diagnostic.Contains(
                "21 bytes", StringComparison.Ordinal));
    }

    [Fact]
    public void Cycle_reports_do_not_repeat_unrelated_constraint_names()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("a")]
            public class Alpha
            {
                public System.Guid Id { get; set; }
                public System.Guid BetaId { get; set; }

                [ForeignKey("fk_alpha_beta", ReferentialAction.Restrict)]
                public Beta Beta { get; set; } = null!;
            }

            [Table("b")]
            public class Beta
            {
                public System.Guid Id { get; set; }
                public System.Guid AlphaId { get; set; }

                [ForeignKey("fk_beta_alpha", ReferentialAction.Restrict)]
                public Alpha Alpha { get; set; } = null!;
            }

            [Table("c")]
            public class Dependent
            {
                public System.Guid Id { get; set; }
                public System.Guid AlphaId { get; set; }

                [ForeignKey("fk_tail", ReferentialAction.Restrict)]
                public Alpha Alpha { get; set; } = null!;
            }
            """);

        var cycles = run.Diagnostics
            .Where(d => d.Contains(
                "DependencyCycle", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(cycles);

        Assert.DoesNotContain(cycles, d =>
            d.Contains("fk_tail", StringComparison.Ordinal));

        Assert.DoesNotContain(cycles, d =>
            d.Contains("'c.<schema>'", StringComparison.Ordinal));

        Assert.False(run.Declares("FixtureSchema"));
    }
}
