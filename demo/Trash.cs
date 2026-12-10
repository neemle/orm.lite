// What this file shows
//   Soft delete and the refusal of restore. It is chapters 5 and 6 of the output.
//   A Draft is deleted, the row stays in the table marked as deleted ("in the trash"), queries stop seeing it, and
//   a restore is refused by name because the entity keeps no row history (the mode is Off).
//
// Library features exercised here
//   [SoftDelete]: DraftOrm.DeleteAsync no longer removes the row; it sets the DeletedAt column. Every Query<Draft>
//       then adds "not deleted" to its WHERE on its own, unless the query says IncludingDeleted().
//   Tenant: a soft-delete entity is scoped to a tenant. With no [SoftDelete(Tenant = ...)] the tenant column is
//       TenantId (the default), which is why Draft has one, and why RestoreAsync takes a tenant id.
//   [Index(..., Unique = true, LiveOnly = true)]: a unique index that counts only rows that are not in the trash, so a
//       deleted draft does not block a new live draft with the same (tenant, title). It needs the capability
//       PartialIndex, which is Native on both providers.
//   RowHistoryMode.Off: the default. The library keeps no history for the entity, so RestoreAsync throws
//       RowHistoryModeException before any SQL is sent.
//
// What to notice in the output
//   - step 5: after the delete, 0 live drafts but 1 when the trash is included: the row was kept.
//   - step 6: the restore is refused and the draft is still in the trash.

using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

// A draft document. Table "drafts" (created by the generated baseline: the entity is Managed).
[Table("drafts")]
[SoftDelete]
// Unique (tenant_id, title) among live rows only (LiveOnly = true).
[Index("tenant_id", "title", Unique = true, LiveOnly = true)]
public sealed class Draft
{
    [Key] public Guid Id { get; set; }

    // The tenant column named by the SoftDelete defaults (TenantId).
    public Guid TenantId { get; set; }

    public string Title { get; set; } = "";

    public int Stars { get; set; }

    // The soft-delete column (the default name is DeletedAt). Null means live; a timestamp means "in the trash".
    // The library sets and clears it; the program does not write it.
    public DateTime? DeletedAt { get; set; }
}

internal static class TrashChapter
{
    // Runs steps 5 and 6 and returns whether every value was what was expected.
    public static async Task<bool> RunAsync(OrmContext db)
    {
        var tenant = Guid.NewGuid();
        var draft = new Draft { Id = Guid.NewGuid(), TenantId = tenant, Title = "first draft", Stars = 1 };

        await DraftOrm.InsertAsync(db, draft);
        draft.Stars = 2;
        await DraftOrm.UpdateAsync(db, draft);
        await DraftOrm.DeleteAsync(db, draft.Id);

        // A normal query hides the deleted row; IncludingDeleted() shows it. Both are limited to this tenant so that
        // the counts do not depend on any other row in the table.
        var live = await DraftOrm.Query(db).Where(d => d.TenantId == tenant).CountAsync();
        var withTrash = await DraftOrm.Query(db).IncludingDeleted().Where(d => d.TenantId == tenant).CountAsync();
        Console.WriteLine($"5. soft delete: {live} live draft(s), {withTrash} including the trash");

        var refused = false;
        try
        {
            await DraftOrm.Query(db).RestoreAsync([draft.Id], tenant);
        }
        catch (RowHistoryModeException)
        {
            refused = true;
        }

        var stillDeleted = await DraftOrm.Query(db).Where(d => d.TenantId == tenant).CountAsync();
        Console.WriteLine($"6. restore: refused by name {refused}, {stillDeleted} live draft(s)");
        return live == 0 && withTrash == 1 && refused && stillDeleted == 0;
    }
}
