using System.Data.Common;

namespace Neemle.OrmLite;

public sealed partial class OrmLiteOptions
{
    public string? Provider { get; set; }

    public string? ConnectionString { get; set; }

    public string? Host { get; set; }

    public int? Port { get; set; }

    public string? Database { get; set; }

    public string? Username { get; set; }

    public string? Password { get; set; }

    public string? Path { get; set; }

    public bool? Pooling { get; set; }

    public int? BusyTimeoutSeconds { get; set; }

    // A read replica for OrmContext.ForReads(): a connection string the provider opens a data source from (the
    // context owns and disposes it), or a data source the caller built and keeps owning. Set one or neither. A
    // provider that does not route reads to a replica refuses either at OrmLite.OpenAsync.
    public string? ReplicaConnectionString { get; set; }

    public DbDataSource? ReplicaDataSource { get; set; }

    public OrmLiteDiagnosticsOptions Diagnostics { get; } = new();
}
