namespace Neemle.OrmLite;

public sealed class GraphRequestException : ArgumentException
{
    internal GraphRequestException(GraphRequestError error, string? path = null, string? reason = null)
        : base($"Graph request refused: {error}." + (reason is null ? "" : " " + reason))
    { Error = error; Path = path; }

    public GraphRequestError Error { get; }
    public string? Path { get; }
}
