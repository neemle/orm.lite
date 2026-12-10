namespace Neemle.OrmLite;

[Flags]
public enum QueryScope
{
    None = 0,
    IncludeDeleted = 1,
    IncludeVersions = 2,
}
