namespace Neemle.OrmLite;

    /// <summary>
    /// Flattens the value object a property holds into columns of the entity's own table: each public scalar property
    /// of that class becomes the column <c>prefix_leaf</c>. One level only; a null object writes every leaf NULL and a
    /// row whose leaves are all NULL reads back as null. A declaration only: the generator reads it from source.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Property)]
    public sealed class EmbeddedAttribute : System.Attribute { public EmbeddedAttribute(string prefix) { } }
