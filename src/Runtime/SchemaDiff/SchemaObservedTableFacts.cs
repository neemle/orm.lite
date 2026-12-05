namespace Neemle.OrmLite;

// ForeignKeys (ORML-359) is additive: a provider that does not report the keys of a table leaves it Unknown, which the
// comparison answers with Incomplete, never with an assumed empty set. The keys are not part of any digest or identity:
// the Constraints stamps already fingerprint them.
public sealed record SchemaObservedTableFacts(
    SchemaFact<IReadOnlyList<SchemaObjectStamp>> Indexes, SchemaFact<IReadOnlyList<SchemaObjectStamp>> Constraints,
    SchemaFact<IReadOnlyList<SchemaObjectStamp>> Triggers,
    SchemaFact<IReadOnlyList<SchemaObjectStamp>> DependentObjects)
{
    public SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> ForeignKeys { get; init; } =
        SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Unknown("foreign-keys-not-observed");
}
