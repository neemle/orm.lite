using System.Data.Common;

namespace Neemle.OrmLite;

public interface ISchemaDiffProvider
{
    Task<SchemaDiffObservation> InspectAsync(DbConnection connection, SchemaDiffInspection request,
             CancellationToken ct);
    Task<ISchemaDiffApplySession> BeginDiffApplyAsync(
        DbConnection connection, SchemaDiffInspection request, CancellationToken ct);

    // The namespace DevelopmentSchemaSync inspects when the caller names none (PostgreSQL: public, SQLite: main). Null
    // means the provider names no default, and the development sync refuses it.
    string? DefaultNamespace => null;
}
