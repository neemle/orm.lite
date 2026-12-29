using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class GeneratedDocumentOrderTests
{
    private const string Source =
        "[SoftDelete] [Table(\"o_alphas\")] public class Alpha { public Guid Id { get; set; } "
        + "public DateTime? DeletedAt { get; set; } } "
        + "[SoftDelete] [Table(\"o_betas\")] public class Beta { public Guid Id { get; set; } "
        + "public DateTime? DeletedAt { get; set; } }";

    [Fact(DisplayName = "one document per type, in the order entity, Purge, Schema, OrmMetaInit")]
    public void The_documents_keep_their_order()
    {
        var (documents, _) = GeneratorRun.Documents(Source);

        var types = documents.Where(d => d.HintName.StartsWith("OrmLite.Entities.", StringComparison.Ordinal))
            .Select(d => d.HintName + " " + string.Join(",", Regex
                .Matches(d.Source, @"^(?:public|internal) static class (\w+)", RegexOptions.Multiline)
                .Select(match => match.Groups[1].Value)));

        Assert.Equal(new[]
        {
            "OrmLite.Entities.0000.g.cs AlphaOrm",
            "OrmLite.Entities.0001.g.cs AlphaPurge",
            "OrmLite.Entities.0002.g.cs BetaOrm",
            "OrmLite.Entities.0003.g.cs BetaPurge",
            "OrmLite.Entities.0004.g.cs UnitGeneratorFixtureSchema",
            "OrmLite.Entities.0005.g.cs OrmMetaInit",
        }, types.ToArray());
    }
}
