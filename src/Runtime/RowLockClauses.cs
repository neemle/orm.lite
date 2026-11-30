#nullable enable
using System;

namespace Neemle.OrmLite;

    // ForUpdate and ForNoKeyUpdate of a query: a dialect that has no such lock refuses, because an unlocked read
    // would silently serve a caller that depends on the lock.
    internal sealed class RowLockClauses
    {
        private readonly RenderState _state;
        private readonly SelectClauses _select;

        internal RowLockClauses(RenderState state, SelectClauses select)
        {
            _state = state;
            _select = select;
        }

        internal void ForUpdate(LockWait wait)
        {
            if (!_state.Allows(Capability.RowLock))
                throw _state.Refusal(Capability.RowLock, "ForUpdate",
                    $"{_state.ProviderName} has no row lock; a caller that needs one cannot be served by an "
                    + "unlocked read.");
            RequireWait(wait, "ForUpdate");
            _select.LockRows(wait);
        }

        // NOWAIT and SKIP LOCKED change what a read does when another transaction holds a row; a provider that has
        // no such choice refuses rather than wait (or lock nothing) behind the caller's back.
        private void RequireWait(LockWait wait, string operation)
        {
            if (!Enum.IsDefined(wait))
                throw new ArgumentOutOfRangeException(nameof(wait), wait, "LockWait is Wait, NoWait or SkipLocked.");
            if (wait != LockWait.Wait && !_state.Allows(Capability.RowLockWait))
                throw _state.Refusal(Capability.RowLockWait, operation,
                    $"{_state.ProviderName} cannot {(wait == LockWait.NoWait ? "fail at once on" : "skip")} a "
                    + "locked row; a caller that needs it cannot be served by a read that waits.");
        }

        internal void ForNoKeyUpdate(LockWait wait)
        {
            if (!_state.Allows(Capability.KeyPreservingRowLock))
                throw _state.Refusal(Capability.KeyPreservingRowLock, "ForNoKeyUpdate",
                    $"{_state.ProviderName} has no key-preserving row lock; a caller that needs to serialise writers "
                    + "of a row WITHOUT blocking a foreign key that references it cannot be served by an unlocked "
                    + "read, and must not be silently handed the stronger lock.");
            RequireWait(wait, "ForNoKeyUpdate");
            _select.LockRowsKeyPreserving(wait);
        }
    }
