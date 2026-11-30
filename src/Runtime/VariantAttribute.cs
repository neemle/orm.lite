namespace Neemle.OrmLite;

    /// <summary>
    /// A sealed subclass of a [SingleTable] root, stored with <c>value</c> in the discriminator column. A declaration only:
    /// the generator reads it from source.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Class)]
    public sealed class VariantAttribute : System.Attribute { public VariantAttribute(string value) { } }
