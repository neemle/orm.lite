namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

public sealed class OwnedObjectRefusalMessageTests
{
    [Fact(DisplayName = "the public owned-object refusal names the object, the provider and that no migration "
        + "statement was executed")]
    public void The_public_owned_object_refusal_states_its_message()
    {
        var refusal = new LibraryOwnedObjectException("postgres", "trigger", "guard");

        Assert.Equal(
            "the trigger 'guard' belongs to the library on provider 'postgres', so a migration cannot drop it with "
            + "DropTrigger or DropFunction; no migration statement was executed.",
            refusal.Message);
        Assert.Equal(("postgres", "trigger", "guard"), (refusal.Provider, refusal.Kind, refusal.Name));
    }
}
