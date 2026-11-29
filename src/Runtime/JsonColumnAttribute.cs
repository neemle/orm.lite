namespace Neemle.OrmLite;

    /// <summary>
    /// Stores a property of any type as a JSON column (<c>jsonb</c> on PostgreSQL, JSON text on SQLite). The generated code
    /// reads and writes it through the static codec the <c>OrmLiteJsonCodec</c> build property names, which has a
    /// <c>string Write&lt;T&gt;(T value)</c> and a <c>T Read&lt;T&gt;(string json)</c>. Without that binding the build fails
    /// with ORMLITE044.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Property)]
    public sealed class JsonColumnAttribute : System.Attribute
    {
    }
