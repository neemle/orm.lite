#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Data.Common;

namespace Neemle.OrmLite;

    public static class Db
    {
        public static bool Exists<T>(Expression<Func<T, bool>> predicate) =>
            throw new InvalidOperationException("Db.Exists is a query marker and cannot be executed directly.");

        public static DateTime Now() =>
            throw new InvalidOperationException("Db.Now is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.ArrayParameter)]
        public static bool AnyOf<TValue>(TValue column, IEnumerable<TValue> values) =>
            throw new InvalidOperationException("Db.AnyOf is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.NullSafeEquality)]
        public static bool NullSafeEquals<TValue>(TValue column, TValue value) =>
            throw new InvalidOperationException("Db.NullSafeEquals is a query marker and cannot be executed directly.");

        public static bool EqualsIgnoreCase(string? column, string? value) =>
            throw new InvalidOperationException("Db.EqualsIgnoreCase is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool JsonKeyEquals(Jsonb? column, string key, string value, JsonValueOrder order) =>
            throw new InvalidOperationException("Db.JsonKeyEquals is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool JsonKeyEquals<TDocument>(TDocument? column, string key, string value, JsonValueOrder order) =>
            throw new InvalidOperationException("Db.JsonKeyEquals is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool JsonHasKey(Jsonb? column, string key) =>
            throw new InvalidOperationException("Db.JsonHasKey is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool JsonHasKey<TDocument>(TDocument? column, string key) =>
            throw new InvalidOperationException("Db.JsonHasKey is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool JsonArrayContainsString(Jsonb? column, string key, string value) =>
            throw new InvalidOperationException("Db.JsonArrayContainsString is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool JsonArrayContainsString<TDocument>(TDocument? column, string key, string value) =>
            throw new InvalidOperationException("Db.JsonArrayContainsString is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool JsonArrayContainsAny(Jsonb? column, string key, IReadOnlyList<string> values) =>
            throw new InvalidOperationException("Db.JsonArrayContainsAny is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool JsonArrayContainsAny<TDocument>(TDocument? column, string key, IReadOnlyList<string> values) =>
            throw new InvalidOperationException("Db.JsonArrayContainsAny is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool MovedFieldIsNull(Jsonb? document, MovedFieldKey key) =>
            throw new InvalidOperationException("Db.MovedFieldIsNull is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool MovedFieldEquals<TValue>(Jsonb? document, MovedFieldKey key, TValue value) =>
            throw new InvalidOperationException("Db.MovedFieldEquals is a query marker and cannot be executed directly.");

        [RequiresCapability(Capability.JsonDocument)]
        public static bool MovedFieldContains(Jsonb? document, MovedFieldKey key, string value) =>
            throw new InvalidOperationException("Db.MovedFieldContains is a query marker and cannot be executed directly.");

        /// <summary>
        /// A custom field of the entity's <see cref="CustomFields"/> property, as T, inside a query (ORML-311): in Where on
        /// either side of ==, !=, &lt;, &lt;=, &gt; and &gt;= against a value or a captured variable, with <c>== null</c> and
        /// <c>!= null</c>, and as the key of OrderBy, OrderByDescending, ThenBy and ThenByDescending. T picks the
        /// comparison: string (text in byte order), Guid, DateOnly (their text), int, long, decimal, double (by numeric
        /// value), bool, DateTimeOffset (by the instant); any other T is a <see cref="NotSupportedException"/> before
        /// any statement, and a build error (ORMLITE060) where T is known at the call. An absent field, a JSON null and a
        /// value of another JSON kind than T read as SQL NULL, on both providers: they never match a comparison,
        /// <c>== null</c> matches them, and an order puts them last. The name matches the grammar of
        /// <see cref="CustomFields"/> (an <see cref="ArgumentException"/> otherwise). Write <c>Db.CustomField&lt;int?&gt;</c>
        /// where the query says <c>== null</c>: <c>Db.CustomField&lt;int&gt;</c> is the same read, but the compiler then
        /// types it as a plain int.
        /// </summary>
        [RequiresCapability(Capability.JsonDocument)]
        public static T? CustomField<T>(CustomFields? fields, string name) =>
            throw new InvalidOperationException("Db.CustomField is a query marker and cannot be executed directly.");

        /// <summary>
        /// True when the custom field is present and not JSON null (ORML-311); false otherwise, so it is safe under a NOT.
        /// </summary>
        [RequiresCapability(Capability.JsonDocument)]
        public static bool CustomFieldHas(CustomFields? fields, string name) =>
            throw new InvalidOperationException("Db.CustomFieldHas is a query marker and cannot be executed directly.");

        /// <summary>
        /// True when the custom field is a list of strings that holds the value (ORML-311); false for an absent field, a
        /// JSON null and a value that is not a list, so it is safe under a NOT.
        /// </summary>
        [RequiresCapability(Capability.JsonDocument)]
        public static bool CustomFieldContains(CustomFields? fields, string name, string value) =>
            throw new InvalidOperationException("Db.CustomFieldContains is a query marker and cannot be executed directly.");
    }
