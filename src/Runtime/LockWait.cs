namespace Neemle.OrmLite;

// What a row lock does when another transaction holds the row: wait for it (the default, what ForUpdate() does),
// fail at once with the database's own lock error (NoWait), or leave the locked rows out of the result (SkipLocked).
public enum LockWait
{
    Wait,
    NoWait,
    SkipLocked,
}
