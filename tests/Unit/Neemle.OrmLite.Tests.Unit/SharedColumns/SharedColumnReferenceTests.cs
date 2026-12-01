// (ORML-263, FULL, round 1): a clash with a property inherited from a base class that comes in as a compilation
// reference is reported at the entity, not at a location the compilation rejects.
using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SharedColumns;

public sealed class SharedColumnReferenceTests
{
    [Fact]
    public void Referenced_base_collision_reports_errors_without_aborting_generation()
    {
        var library = Generate.Library("""
            public class Base<T>
            {
                [Column("x")]
                public T A { get; set; }
            }
            """);

        var run = Generate.Run("""
            [Table("things")]
            public class Thing : Library.Base<int>
            {
                public int Id { get; set; }

                [Column("x")]
                public int B { get; set; }
            }
            """, library);

        Assert.DoesNotContain(run.Diagnostics,
            d => d.Id is "ORMLITE031" or "CS8784" or "CS8785");

        var errors = run.Diagnostics
            .Where(d => d.Id == "ORMLITE023")
            .ToArray();

        Assert.Equal(2, errors.Length);
        Assert.All(errors,
            d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));

        var inherited = Assert.Single(errors,
            d => d.GetMessage().Contains(
                "Property 'Thing.A'", StringComparison.Ordinal));
        var local = Assert.Single(errors,
            d => d.GetMessage().Contains(
                "Property 'Thing.B'", StringComparison.Ordinal));

        Assert.True(inherited.Location.IsInSource);
        Assert.True(local.Location.IsInSource);
        Assert.Same(local.Location.SourceTree,
            inherited.Location.SourceTree);

        Assert.Equal("Thing", Spelled(inherited));
        Assert.Equal("B", Spelled(local));
        Assert.Contains("'B'", inherited.GetMessage());
        Assert.Contains("'A'", local.GetMessage());

        Assert.False(string.IsNullOrWhiteSpace(run.Text));
        Assert.Empty(run.CompileErrors);
    }

    private static string Spelled(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!
            .GetText()
            .ToString(diagnostic.Location.SourceSpan);
}
