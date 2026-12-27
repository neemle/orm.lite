using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Postgres.PostgresLowering;

namespace Neemle.OrmLite.Postgres;

// ORML-388 (F3 ADR, D2): the unit's decision for a sequence, taken against the live catalogue inside its transaction,
// as a block. A CreateSequence with IfNotExists reads the relation of that name in the schema a create would land in:
// none, and the sequence is created and marked ('ormlite:created:<version of the migration>', a comment on the
// sequence); a sequence, and nothing is planned, so its options are not read (the engine skips before it validates
// them too); any other relation, and the unit is refused by name and kind, which rolls it back with nothing recorded.
// The derived inverse of that create is a DropSequence with OnlyIfCreated: it drops the sequence only when the marker
// is the one this migration's own create wrote, and leaves any other (a sequence another migration or another tool
// made, one created before the marker existed, one whose comment was replaced). A strict create and a DropSequence
// the caller wrote are the plain statements and do not come here.
internal static class PostgresSequenceOwnership
{
    internal static Node? Plan(Node operation, string? version) => operation switch
    {
        CreateSequence { IfNotExists: true } create => Create(create, version),
        DropSequence { OnlyIfCreated: true } drop => Drop(drop, version),
        _ => null,
    };

    private static string Marker(string? version) => PostgresDdlDataLiterals.SequenceMarkerPrefix + version;

    private static Node Create(CreateSequence n, string? version)
    {
        var kind = Id(PostgresDdlDataLiterals.KindVariable);
        var inSchema = new PgCast(Call(PostgresDdlDataLiterals.CatalogSchema + "current_schema"), "regnamespace");
        var read = new PgQuery(
            L(new PgCast(Id("c.relkind"), "text")),
            new PgRelation(PostgresDdlDataLiterals.CatalogSchema + "pg_class", "c"),
            new Where(L(Eq(Id("c.relname"), S(LookupName("sequence", n.Sequence))), Eq(Id("c.relnamespace"), inSchema))),
            Into: PostgresDdlDataLiterals.KindVariable);
        var mark = new PgComment("SEQUENCE", new TableRef(n.Sequence), null, S(Marker(version)));
        var refuse = new PgIf(
            new Compare(CompareOp.NotEqual, kind, S("S")),
            L(new PgRaise(
                S(PostgresDdlDataLiterals.SequenceKindMessage),
                L(S(n.Sequence), new PgDataLiteral(PostgresDdlDataLiterals.RelationKindWord)))),
            NodeList.Empty);
        return new PgBlock(
            "sq",
            L(new PgDeclare(PostgresDdlDataLiterals.KindVariable, "text")),
            L(read, new PgIf(new IsNull(kind), L(n with { IfNotExists = false }, mark), L(refuse))));
    }

    private static Node Drop(DropSequence n, string? version)
    {
        var owned = new PgExists(false, new PgQuery(
            L(new IntLit(1)),
            new PgRelation(PostgresDdlDataLiterals.CatalogSchema + "pg_class", "c"),
            new Where(L(
                Eq(Id("c.oid"), CatalogRegclass("sequence", n.Sequence)),
                Eq(Id("c.relkind"), S("S")),
                Eq(Call(PostgresDdlDataLiterals.CatalogSchema + "obj_description", Id("c.oid"), S("pg_class")),
                    S(Marker(version)))))));
        var plain = n with { OnlyIfCreated = false };
        return new PgBlock("sq", NodeList.Empty, L(new PgIf(owned, L(plain), NodeList.Empty)));
    }
}
