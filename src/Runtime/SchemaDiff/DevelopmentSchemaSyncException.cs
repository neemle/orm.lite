namespace Neemle.OrmLite;

public sealed class DevelopmentSchemaSyncException : InvalidOperationException
{
    internal DevelopmentSchemaSyncException(SchemaDiffReport report) : base(Describe(report)) => Report = report;

    public SchemaDiffReport Report { get; }

    private static string Describe(SchemaDiffReport report) =>
        "development schema sync applies only a missing table or a missing nullable column; nothing was applied ("
        + report.Status + "). Changes: ["
        + string.Join("; ", report.Changes.Select(c =>
            c.Kind + " " + c.Object.Table + (c.Object.Column is null ? "" : "." + c.Object.Column)
            + " (" + c.Impact + ", " + c.Category + ")"))
        + "]. Diagnostics: [" + string.Join("; ", report.Diagnostics) + "].";
}
