namespace Neemle.OrmLite;

internal interface INamesHeld
{
    IEnumerable<(string Kind, string Name)> NamesHeld();
}
