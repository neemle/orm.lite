#nullable enable
using System;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

    public sealed partial class MigrationBuilder
    {
        /// <summary>
        /// Drops the trigger <paramref name="name"/> of <paramref name="table"/>. With <paramref name="ifExists"/> (the
        /// default) a trigger that is not there is not an error; without it a missing trigger fails the unit. The
        /// triggers row history installs are refused by name, before any statement of the migration runs. Lossy: the
        /// trigger's body is not kept, so the operation has no derived Down.
        /// </summary>
        public MigrationBuilder DropTrigger(string table, string name, bool ifExists = true)
        {
            ArgumentException.ThrowIfNullOrEmpty(table, nameof(table));
            ArgumentException.ThrowIfNullOrEmpty(name, nameof(name));
            return Add(new DropTrigger(table, name, ifExists));
        }

        /// <summary>
        /// Drops the function <paramref name="name"/> that takes no argument (the signature is the name alone: an
        /// overload with arguments stays). Needs <see cref="Capability.StoredFunction"/>; a provider without it refuses
        /// the migration before any statement runs. Nothing cascades: a function a trigger still uses fails, so drop
        /// the trigger first. The function row history installs is refused by name. Lossy, no derived Down.
        /// </summary>
        public MigrationBuilder DropFunction(string name, bool ifExists = true)
        {
            ArgumentException.ThrowIfNullOrEmpty(name, nameof(name));
            return Add(new DropFunction(name, ifExists));
        }
    }
