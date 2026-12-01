namespace Neemle.OrmLite;

    /// <summary>
    /// One mapped property of an [ExternalMapping] model, by name (write it as <c>nameof(Model.Property)</c>), with its
    /// column. Key marks the key; a model property with no [ExternalColumn] is not mapped. A declaration only: the
    /// generator reads it from source.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Class, AllowMultiple = true)]
    public sealed class ExternalColumnAttribute : System.Attribute
    {
        public ExternalColumnAttribute(string property, string column) { }

        public bool Key { get; set; }
    }
