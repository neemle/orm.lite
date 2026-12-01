namespace Neemle.OrmLite.Tests.Integration;

// An ordinary view over the same table, for the contrast.
[View("mv_plain")]
public sealed class MvPlain
{
    public Guid Id { get; set; }

    public string Label { get; set; } = "";
}
