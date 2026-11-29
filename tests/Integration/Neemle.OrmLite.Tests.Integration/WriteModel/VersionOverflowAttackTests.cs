// §803 FULL proposal (ORML-119/120/121/127, FULL, round 1); placed unchanged except mechanical fixes for QA execution.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class VersionOverflowAttackTests(SqliteEngine engine)
    : IClassFixture<SqliteEngine>
{
    [Fact]
    public async Task Exhausted_version_must_not_modify_the_row()
    {
        var doc = new Doc
        {
            Id = Guid.NewGuid(),
            Title = "version-boundary"
        };
        await DocOrm.InsertAsync(engine.Db, doc);

        await engine.ScalarAsync(
            "UPDATE it_docs SET version = 9223372036854775807 " +
            "WHERE title = 'version-boundary'");

        doc.Version = long.MaxValue;
        doc.Title = "overflow-written";

        var error = await Record.ExceptionAsync(() =>
            DocOrm.UpdateAsync(engine.Db, doc));

        Assert.NotNull(error);
        Assert.Equal(long.MaxValue, doc.Version);
        Assert.Equal(1L, await engine.ScalarAsync(
            "SELECT COUNT(*) FROM it_docs " +
            "WHERE title = 'version-boundary' " +
            "AND version = 9223372036854775807 " +
            "AND typeof(version) = 'integer'"));
    }
}
