namespace Neemle.OrmLite;

    /// <summary>
    /// Stores a property of any type Neemle.JsonLite can write as a JSON column (<c>jsonb</c> on PostgreSQL, JSON text on
    /// SQLite). The generated code reads and writes it through <c>Neemle.JsonLite.JsonCodec</c>; the package registers this
    /// attribute as a JsonLite root, so there is nothing to bind. A type JsonLite cannot write is a JSONLITE build error.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Property)]
    public sealed class JsonColumnAttribute : System.Attribute
    {
    }
