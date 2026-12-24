namespace Neemle.OrmLite;

public sealed class UnknownSequenceException : InvalidOperationException
{
    public UnknownSequenceException(string provider, string name)
        : base($"sequence '{TextDefects.Shown(name)}' does not exist on provider '{provider}'.")
    {
        Provider = provider;
        Name = name;
    }

    public string Provider { get; }

    public string Name { get; }
}
