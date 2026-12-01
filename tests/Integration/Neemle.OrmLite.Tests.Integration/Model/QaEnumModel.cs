namespace Neemle.OrmLite.Tests.Integration.Model;

// QA probe for ORML-309 (not for merge): an enum as a [JsonColumn].
public enum QaLevel { Low, High }

[Table("it_qa_enum_docs")]
public sealed class QaEnumDoc
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";

    [JsonColumn] public QaLevel Plain { get; set; }

    [JsonColumn] public QaLevel? Maybe { get; set; }

    [JsonColumn] public List<QaLevel> Many { get; set; } = [];
}
