// §803 FULL proposal (ORML-119/120/121, FULL pass 3, round 2); placed unchanged except mechanical fixes for QA execution.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class CompositeValidationP3R2Tests
{
    [Fact]
    public async Task An_empty_composite_must_not_delete_by_version_alone()
    {
        var store = new FakeDatabase().Answer(2);
        await using var db = store.Context();

        var error = await Record.ExceptionAsync(async () =>
        {
            var descriptor = EntityDescriptor.Of("Document", "documents", true)
                .Property("Id", "id", ColumnType.Int64, false, false)
                .Property("Revision", "revision", ColumnType.Int64, false, false)
                .CompositeKey()
                .RowVersion("Revision");

            await OrmExec.DeleteEntityAsync(db, descriptor, [], 1L);
        });

        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(store.Executed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Scalar_key_operations_must_validate_the_declaration(bool read)
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            var descriptor = EntityDescriptor.Of("Document", "documents", true)
                .Property("Id", "id", ColumnType.Int64, false, true)
                .Property("Note", "note", ColumnType.Text, true, false)
                .CompositeKey("Missing");

            if (read)
                _ = EntityStatements.Get(descriptor, 7L);
            else
                _ = EntityStatements.Delete(descriptor, 7L);
        });
    }
}
