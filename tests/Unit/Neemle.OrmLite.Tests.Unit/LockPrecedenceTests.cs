using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-233: of several lock calls on one query the last one decides, strength and wait policy together; nothing of an
// earlier call is kept.
public sealed class LockPrecedenceTests
{
    private const string Select = "SELECT * FROM \"branches\" WHERE \"id\" = @p0 ";

    private static Query<Branch> One() => Model.Branches(Model.Pg()).Where(b => b.Id == 1);

    [Fact]
    public void A_plain_lock_after_a_key_preserving_one_is_the_plain_lock()
    {
        Assert.Equal(Select + "FOR UPDATE", One().ForNoKeyUpdate().ForUpdate().RenderSelect());
        Assert.Equal(Select + "FOR UPDATE", One().ForNoKeyUpdate(LockWait.SkipLocked).ForUpdate().RenderSelect());
        Assert.Equal(Select + "FOR UPDATE SKIP LOCKED",
            One().ForNoKeyUpdate(LockWait.NoWait).ForUpdate(LockWait.SkipLocked).RenderSelect());
    }

    [Fact]
    public void A_key_preserving_lock_after_a_plain_one_is_the_key_preserving_lock()
    {
        Assert.Equal(Select + "FOR NO KEY UPDATE", One().ForUpdate(LockWait.NoWait).ForNoKeyUpdate().RenderSelect());
        Assert.Equal(Select + "FOR NO KEY UPDATE SKIP LOCKED",
            One().ForNoKeyUpdate().ForUpdate().ForNoKeyUpdate(LockWait.SkipLocked).RenderSelect());
    }
}
