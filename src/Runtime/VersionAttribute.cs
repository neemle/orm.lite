namespace Neemle.OrmLite;

    /// <summary>
    /// Marks one long property as the row version for optimistic concurrency: the generated insert writes 1, the generated
    /// update and delete match the version the entity carries and the update advances it by one. When no row matches, the
    /// call throws <see cref="OptimisticConcurrencyException"/>.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Property)]
    public sealed class VersionAttribute : System.Attribute
    {
    }
