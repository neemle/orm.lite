using Neemle.OrmLite;

namespace PackConsumer
{
    [Table("probe_docs")]
    public sealed class ProbeDoc
    {
        [Key] public Guid Id { get; set; }

        public string Name { get; set; } = "";
    }

    // ORML-310: CustomFields is a type of the Runtime assembly over Neemle.JsonLite's JsonLiteValue, so a project that
    // references only a provider package must resolve Neemle.JsonLite through the core package to compile this.
    public static class ProbeCustomFieldsUse
    {
        public static int Use()
        {
            var fields = new CustomFields().Set("count", 3).Set("note", "x");
            return fields.Get<int>("count") + fields.Count;
        }
    }
}

[Table("probe_global_docs")]
public sealed class ProbeGlobalDoc
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";
}
