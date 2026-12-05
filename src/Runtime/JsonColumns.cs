#nullable enable
using System;

namespace Neemle.OrmLite;

    /// <summary>
    /// The calls the generated code of a <see cref="JsonColumnAttribute"/> property makes: a value becomes the
    /// <see cref="Jsonb"/> document its codec writes, and a null value stays SQL NULL.
    /// </summary>
    public static class JsonColumns
    {
        public static Jsonb? Document<T>(T? value, Func<T, string> write) where T : class
        {
            ArgumentNullException.ThrowIfNull(write);
            return value is null ? null : Jsonb.FromStorage(write(value));
        }

        public static Jsonb? Document<T>(T? value, Func<T, string> write) where T : struct
        {
            ArgumentNullException.ThrowIfNull(write);
            return value is null ? null : Jsonb.FromStorage(write(value.Value));
        }

        /// <summary>The writer of a column, for a value that reaches a <see cref="Row{T}"/> or a Set untyped.</summary>
        public static Func<object, string> Writer<T>(Func<T, string> write)
        {
            ArgumentNullException.ThrowIfNull(write);
            return value => value is T typed
                ? write(typed)
                : throw new ArgumentException(
                    "a [JsonColumn] value must be a " + typeof(T).Name + ", not a "
                    + (value?.GetType().Name ?? "null") + ".",
                    nameof(value));
        }
    }
