using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Corpus;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Calculated;

[Collection(ProcessStateCollection.Name)]
[ForgetsFixtureMigrations]
public sealed class CalculatedFieldRenderingTests
{
    private static GeneratedModel Model => CalculatedNotes.Model;

    private static object? Call(string method, params object?[] args) => CalculatedNotes.Call(method, args);

    [Theory(DisplayName = "[SEC][UC-001] calculated values cannot bypass source redaction")]
    [InlineData("Mask")]
    [InlineData("MaskWhen")]
    public async Task Redacted_source_refuses_before_execution(string operation)
    {
        Model.RunModuleInitializer();
        var log = new RecordingLog();
        await using var db = new OrmContext(new RecordingDataSource(log, "primary"), PostgresProvider.Instance);
        var error = await Assert.ThrowsAsync<NotSupportedException>(async () =>
            await Assert.IsAssignableFrom<Task>(Call(operation, db)));
        Assert.Contains("source", error.Message);
        Assert.Equal("", log.Render());
    }

    [Fact(DisplayName = "[UC-001] virtual properties are excluded from physical predicates and storage")]
    public void Virtual_is_not_a_physical_column()
    {
        Model.RunModuleInitializer();
        var descriptor = Model.Descriptor("Note");
        Assert.Equal(["id", "label"], descriptor.ColumnNames);
        Assert.Single(descriptor.Calculated);
        Assert.Throws<InvalidOperationException>(() => descriptor.ColumnOf("LowerLabel"));
        var sql = GeneratedModel.Text(EntityStatements.Get(descriptor, Guid.NewGuid()));
        Assert.Contains("lower(\"label\") AS \"lower_label\"", sql);
        var ddl = string.Join(" ", GeneratedModel.Render(EntityStatements.CreateTables(descriptor)));
        Assert.DoesNotContain("lower_label", ddl);
        var log = new RecordingLog();
        var db = new OrmContext(new RecordingDataSource(log, "primary"), PostgresProvider.Instance);
        Assert.Throws<InvalidOperationException>(() => Call("Filter", db));
    }
}
