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

    // Pool and session settings the provider applies to the data source it creates for each lane of a context. A
    // value the provider cannot honour, or that the connection string already carries, is refused by name when the
    // data source is created (docs/configuration.md).
    public int? MaxPoolSize { get; set; }

    public int? MinPoolSize { get; set; }

    public string? ApplicationName { get; set; }

    public int? CommandTimeoutSeconds { get; set; }

    public int? BusyTimeoutSeconds { get; set; }

    public OrmLiteDiagnosticsOptions Diagnostics { get; } = new();
}
