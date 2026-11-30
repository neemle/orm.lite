namespace Neemle.OrmLite;

    /// <summary>
    /// Maps an abstract root and its sealed [Variant] subclasses into ONE table: the shared and every variant's own
    /// columns, plus a discriminator column that holds the variant's value. Reading the root returns the concrete variant.
    /// A declaration only: the generator reads it from source.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Class)]
    public sealed class SingleTableAttribute : System.Attribute
    {
        public SingleTableAttribute(string table, string discriminatorColumn) { }
    }
