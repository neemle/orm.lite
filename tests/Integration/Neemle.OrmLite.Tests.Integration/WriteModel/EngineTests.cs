namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>The base of a test class that runs on one engine; a PostgreSQL test skips without a server.</summary>
public abstract class EngineTests<TEngine>(TEngine engine) : IClassFixture<TEngine> where TEngine : Engine
{
    protected TEngine Engine { get; } = engine;

    protected OrmContext Db
    {
        get
        {
            Skip.If(typeof(TEngine) == typeof(PostgresEngine) && !PostgresEngine.Available,
                Integration.Engine.PostgresVariable + " is not set");
            return Engine.Db;
        }
    }
}
