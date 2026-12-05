using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Postgres.PostgresLowering;

namespace Neemle.OrmLite.Postgres;

// ORML-287, ORML-387 (F3 ADR, D3): the block a PostgreSQL RenameTable is written as. Row history is one shared table
// keyed by the name of the table, written by triggers that stay attached through a rename, so a table that carries
// either of them is refused. One block, in this order: the source is resolved and its kind read (a relation that is
// not a table or a partitioned table is refused by name and kind), the table is locked (so no history install can
// commit between the check and the rename), the name must still be the same object, the history triggers of that
// object are read, then the rename. A source that does not exist is left to the lock, which raises the engine's own
// error. Every catalogue relation and function of the block is pg_catalog-qualified, so a relation or function of the
// same name earlier on the search path cannot replace it (operators and type names rely on an implicit pg_catalog,
// which an explicit search_path that lists pg_catalog late defeats).
internal static class PostgresRenameGuard
{
    private const string SourceOid = "src_oid";

    internal static Node Block(RenameTable n) => new PgBlock(
        "rn",
        L(new PgDeclare(SourceOid, "oid"), new PgDeclare(PostgresDdlDataLiterals.KindVariable, "text")),
        L(ReadOid(n), ReadKind(), RefuseKind(n), Lock(n), RefuseMoved(n), RefuseHistory(n), n));

    private static PgQuery Resolve(Node column, string into, Node key) => new(
        L(column),
        new PgRelation(PostgresDdlDataLiterals.CatalogSchema + "pg_class", "c"),
        new Where(L(Eq(Id("c.oid"), key))),
        Into: into);

    private static PgQuery ReadOid(RenameTable n) => Resolve(Id("c.oid"), SourceOid, CatalogRegclass(n.From));

    private static PgQuery ReadKind() =>
        Resolve(new PgCast(Id("c.relkind"), "text"), PostgresDdlDataLiterals.KindVariable, Id(SourceOid));

    // A name that did not resolve leaves the kind null, and a comparison with null is not true: the lock answers for
    // it.
    private static PgIf RefuseKind(RenameTable n) => new(
        new PgAll(L(Differs("r"), Differs("p"))),
        L(new PgRaise(
            S(PostgresDdlDataLiterals.RenameKindMessage),
            L(S(n.From), new PgDataLiteral(PostgresDdlDataLiterals.RelationKindWord)))),
        NodeList.Empty);

    private static Compare Differs(string kind) =>
        new(CompareOp.NotEqual, Id(PostgresDdlDataLiterals.KindVariable), S(kind));

    private static PgDataLiteral Lock(RenameTable n) =>
        new(PostgresNames.Splice(PostgresDdlDataLiterals.LockTableTemplate, PostgresNames.Ident(n.From)).Text);

    // After the lock the name must still be the object whose kind was read; a name that no longer resolves is not it
    // either.
    private static PgIf RefuseMoved(RenameTable n) => new(
        new Or(
            new Compare(CompareOp.NotEqual, CatalogRegclass(n.From), Id(SourceOid)),
            new IsNull(CatalogRegclass(n.From))),
        L(new PgRaise(S(PostgresDdlDataLiterals.RenameMovedMessage), L(S(n.From)))),
        NodeList.Empty);

    private static PgIf RefuseHistory(RenameTable n) => new(
        new PgExists(false, new PgQuery(
            L(new IntLit(1)),
            new PgRelation(PostgresDdlDataLiterals.CatalogSchema + "pg_trigger", "g"),
            new Where(L(Eq(Id("g.tgrelid"), Id(SourceOid)), new InList(Id("g.tgname"), HistoryTriggers()))))),
        L(new PgRaise(S(PostgresDdlDataLiterals.RenameHistoryMessage), L(S(n.From)))),
        NodeList.Empty);

    private static NodeList HistoryTriggers() =>
        L(S(PostgresDdlDataLiterals.RowHistoryUpdateTrigger), S(PostgresDdlDataLiterals.RowHistoryDeleteTrigger));
}
