namespace Neemle.OrmLite;

    /// <summary>
    /// Marks the sole int or long [Key] as produced by the database: the generated insert leaves it out, reads the value
    /// the database gave the row (INSERT ... RETURNING) and sets it on the entity.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Property)]
    public sealed class DatabaseGeneratedAttribute : System.Attribute
    {
    }
