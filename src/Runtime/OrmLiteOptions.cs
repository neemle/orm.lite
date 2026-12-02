using System.Data.Common;

namespace Neemle.OrmLite;

public sealed partial class OrmLiteOptions
{
    public string? Provider { get; set; }

    public string? ConnectionString { get; set; }

    // A connection URL, postgres://user:password@host:port/database?option=value or sqlite:file.db?mode=rwc, which the
    // provider reads in place of ConnectionString and the discrete options; it is refused beside any of them
    // (docs/configuration.md).
    public string? Url { get; set; }

    public string? Host { get; set; }

    public int? Port { get; set; }

    public string? Database { get; set; }

    public string? Username { get; set; }

    public string? Password { get; set; }

    public string? Path { get; set; }

    public bool? Pooling { get; set; }

    // Pool and session settings the provider applies to the data source it creates for each lane of a context. A
    // value the provider cannot honour, or that the connection string already carries, is refused by name when the
    // data source is created (docs/configuration.md).
    public int? MaxPoolSize { get; set; }

    public int? MinPoolSize { get; set; }

    public string? ApplicationName { get; set; }

    public int? CommandTimeoutSeconds { get; set; }

    public int? BusyTimeoutSeconds { get; set; }

    // A read replica for OrmContext.ForReads(): a connection string the provider opens a data source from (the
    // context owns and disposes it), or a data source the caller built and keeps owning. Set one or neither. A
    // provider that does not route reads to a replica refuses either at OrmLite.OpenAsync.
    public string? ReplicaConnectionString { get; set; }

    public DbDataSource? ReplicaDataSource { get; set; }

    public OrmLiteDiagnosticsOptions Diagnostics { get; } = new();

    // The admission queue's limits per lane (OrmLite:Admission:Request:MaxActive and OrmLite:Admission:Background:MaxActive).
    public OrmLiteAdmissionOptions Admission { get; } = new();
}
