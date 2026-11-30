namespace Neemle.OrmLite;

    /// <summary>
    /// Maps a model type that carries no ORM attributes (one you cannot or do not want to edit) to <c>table</c>. Put it
    /// on a static partial class of your own together with one [ExternalColumn] per mapped property; the generator emits
    /// the same repository, descriptor and baseline for the model as it would for an attributed [Table] class. A
    /// declaration only: the generator reads it from source.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Class)]
    public sealed class ExternalMappingAttribute : System.Attribute
    {
        public ExternalMappingAttribute(System.Type model, string table) { }
    }
