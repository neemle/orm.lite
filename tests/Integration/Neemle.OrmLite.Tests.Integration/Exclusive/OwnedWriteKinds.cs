using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Joins;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// The ways the library writes on a connection of its own (it takes the SQLite writer gate first and leases afterwards),
// one per owned writer site of the runtime (the three typed-statement members included), run against the three-author database of ExclusiveDatabase.
public enum OwnedWrite
{
    RowInsert, RowUpdate, RowDelete, EntityInsert, EntityUpdate, EntityDelete, QueryUpdate, QueryDelete, QueryUpsert,
    InsertMany, Maintenance, TypedRows, TypedScalar, TypedNonQuery, Returning,
}

internal static class OwnedWrites
{
    internal static readonly Guid Aster = Guid.Parse("30000000-0000-0000-0000-000000000001");

    internal static Task RunAsync(OwnedWrite kind, OrmContext db)
    {
        var id = Guid.NewGuid();
        var d = JoinAuthorOrm.Descriptor;
        JoinAuthorOrm.Query(db);
        var written = new Row<JoinAuthor>().With(a => a.Id, id).With(a => a.Name, "written");
        return kind switch
        {
            OwnedWrite.RowInsert => OrmExec.InsertAsync(db, d, OrmExec.Row(id, "row")),
            OwnedWrite.RowUpdate => OrmExec.UpdateAsync(db, d, OrmExec.Row(Aster, "row-updated")),
            OwnedWrite.RowDelete => OrmExec.DeleteAsync(db, d, id),
            OwnedWrite.EntityInsert => JoinAuthorOrm.InsertAsync(db, new JoinAuthor { Id = id, Name = "entity" }),
            OwnedWrite.EntityUpdate => JoinAuthorOrm.UpdateAsync(db, new JoinAuthor { Id = Aster, Name = "entity-updated" }),
            OwnedWrite.EntityDelete => JoinAuthorOrm.DeleteAsync(db, id),
            OwnedWrite.QueryUpdate => JoinAuthorOrm.Query(db).Where(a => a.Id == Aster).Set(a => a.Name, "query").UpdateAsync(),
            OwnedWrite.Returning => JoinAuthorOrm.Query(db).Where(a => a.Id == Aster).Set(a => a.Name, "returning")
                .UpdateReturningAsync([a => a.Id]),
            OwnedWrite.QueryDelete => JoinAuthorOrm.Query(db).Where(a => a.Id == id).DeleteAsync(),
            OwnedWrite.QueryUpsert => JoinAuthorOrm.Query(db).UpsertAsync(written, [a => a.Id], OnConflict.DoNothing),
            OwnedWrite.InsertMany => JoinAuthorOrm.Query(db).InsertManyAsync([written]),
            OwnedWrite.Maintenance => db.Maintenance.AnalyzeAsync(),
            OwnedWrite.TypedRows => TypedAuthorWrites.Rows(db),
            OwnedWrite.TypedScalar => TypedAuthorWrites.Scalar(db),
            OwnedWrite.TypedNonQuery => TypedAuthorWrites.NonQuery(db),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown owned write"),
        };
    }

    public static TheoryData<OwnedWrite> All => new(Enum.GetValues<OwnedWrite>());
}
