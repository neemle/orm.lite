namespace Neemle.OrmLite;

/// <summary>
/// The database answered a maintenance command with something the provider does not recognise. The library never guesses
/// what such an answer means. The message names the operation and the shape of the answer, never connection details.
/// </summary>
public sealed class MaintenanceUnexpectedResponseException(MaintenanceOperation operation, string detail)
    : Exception("maintenance operation " + operation + " got an answer the provider does not recognise: " + detail)
{
    /// <summary>The operation whose command answered.</summary>
    public MaintenanceOperation Operation { get; } = operation;
}
