namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

internal static class FreshCredential
{
    internal static string New() => "c" + Guid.NewGuid().ToString("N");
}
