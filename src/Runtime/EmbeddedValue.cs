#nullable enable
using System;

namespace Neemle.OrmLite;

/// <summary>What the generated code of an entity reads a non-nullable [Embedded] property through.</summary>
public static class EmbeddedValue
{
    /// <summary>
    /// The object of a non-nullable [Embedded] property, or an ArgumentException when it holds null: only a nullable
    /// container (Address?) is written as NULL leaves.
    /// </summary>
    public static T Required<T>(T? value, string property) where T : class =>
        value ?? throw new ArgumentException(
            "the [Embedded] property '" + property + "' is not nullable but holds null; assign an object, or declare "
            + "the property nullable to store a null object as NULL leaves.", property);
}
