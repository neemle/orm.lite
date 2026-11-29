#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Neemle.OrmLite;

/// <summary>
/// ORML-127: lifecycle hooks of the generated insert, update and delete of one entity type, registered on a context with
/// <see cref="OrmSubscribers.Subscribe{T}(OrmContext, IEntitySubscriber{T})"/>. Implement only the hooks you need.
/// A Before hook runs before any SQL is sent: it may change the entity (the change is written), and an exception from it
/// aborts the call with nothing sent. An After hook runs once the database has acknowledged the write: an exception from
/// it reaches the caller, and the write has already happened. A delete takes a key, not an entity, so its hooks receive
/// a read-only copy of the key values in key order. Bulk writes, Query Set/Delete, graph save and raw SQL do not run
/// hooks.
/// </summary>
public interface IEntitySubscriber<in T> where T : class
{
    ValueTask BeforeInsertAsync(T entity) => default;

    ValueTask AfterInsertAsync(T entity) => default;

    ValueTask BeforeUpdateAsync(T entity) => default;

    ValueTask AfterUpdateAsync(T entity) => default;

    ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key) => default;

    ValueTask AfterDeleteAsync(IReadOnlyList<object?> key) => default;
}
