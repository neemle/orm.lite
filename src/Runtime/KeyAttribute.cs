namespace Neemle.OrmLite;

    /// <summary>
    /// Marks a key property. One [Key] is the entity's key. Two to four [Key(Order = n)] properties, numbered 1 to n, form
    /// one composite key: every keyed get, update and delete takes all of them, in that order.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Property)]
    public sealed class KeyAttribute : System.Attribute
    {
        /// <summary>The position of this part in a composite key, from 1; 0 (the default) for a single key.</summary>
        public int Order { get; set; }
    }
