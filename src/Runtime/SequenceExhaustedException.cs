namespace Neemle.OrmLite;

public sealed class SequenceExhaustedException : InvalidOperationException
{
    public SequenceExhaustedException(string provider, string name)
        : base($"sequence '{TextDefects.Shown(name)}' on provider '{provider}' has no value left in its range.")
    {
        Provider = provider;
        Name = name;
    }

    public string Provider { get; }

    public string Name { get; }
}
