// §803 reviewer test (ORML-367, FULL, round 2, finding F6-R2-2); placed as proposed, then adapted by the item's DEV:
// the member of each refusal is asserted exactly and the well-formed controls are added. A column change writes both
// of its names quoted and was in neither list of NameRules, so Validate accepted a NUL or a lone surrogate that Compile
// refused with the writer's member rather than the node's (ORML-399).
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class AlterColumnNameTextTests
{
    // A lone surrogate does not survive an attribute argument (it reads back as U+FFFD), so it comes as theory data.
    public static TheoryData<string> Defects => ["a\0b", "a\uD800b"];

    public static TheoryData<string> Names => ["title", "a\"b", "a😀b", new string('n', 63)];

    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    [Theory(DisplayName = "Validate and Compile refuse a NUL or lone surrogate in the table or the column of a column "
        + "change by node and kind")]
    [MemberData(nameof(Defects))]
    public void A_defective_column_change_name_is_refused_by_validate_and_compile(string name)
    {
        (AlterColumn Node, string Member)[] cases =
        [
            (new AlterColumn(name, "title", DropDefault: true), "AlterColumn.table"),
            (new AlterColumn("docs", name, DropDefault: true), "AlterColumn.column"),
        ];

        foreach (var (node, member) in cases)
            foreach (var provider in Providers)
            {
                var validate = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, provider));
                var compile = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, provider));

                Assert.Equal(member, validate.ParamName);
                Assert.Equal(member, compile.ParamName);
                Assert.DoesNotContain('\0', validate.Message);
            }
    }

    [Theory(DisplayName = "a well-formed table and column name of a column change passes Validate on both providers")]
    [MemberData(nameof(Names))]
    public void A_well_formed_name_passes(string name)
    {
        foreach (var provider in Providers)
        {
            DdlCompiler.Validate(new AlterColumn(name, "title", DropDefault: true), provider);
            DdlCompiler.Validate(new AlterColumn("docs", name, DropDefault: true), provider);
        }
    }
}
