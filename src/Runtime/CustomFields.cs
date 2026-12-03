#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using Neemle.JsonLite;

namespace Neemle.OrmLite;

/// <summary>
/// The custom fields of one entity: named, typed values the application defines, stored by the ORM in one hidden JSON
/// object column (jsonb on PostgreSQL, JSON text on SQLite) that the entity's <see cref="CustomFields"/> property maps
/// (ORML-310). The developer handles no JSON text, no Jsonb and no codec: a field is read with <see cref="Get{T}"/> or
/// <see cref="TryGet{T}"/> and written with <see cref="Set{T}"/> or <see cref="Remove"/>.
/// <para>
/// A name matches [A-Za-z_][A-Za-z0-9_]{0,62} and is case-sensitive (<c>Colour</c> and <c>colour</c> are two fields);
/// any other name is an <see cref="ArgumentException"/> before anything happens. A value is a string, bool, int, long,
/// decimal, double, Guid, DateOnly, DateTimeOffset, IReadOnlyList&lt;string&gt; or JsonLiteValue; any other type is a
/// <see cref="CustomFieldException"/>, and a build error (ORMLITE059) where the type is known at the call. Nullable
/// value types are not supported. A number keeps the text it was written with, so a decimal keeps its scale (1.50 stays
/// 1.50); a double is stored by value and may be printed again by the database. Setting null removes the field (write
/// <c>Set&lt;string&gt;(name, null)</c>: a bare <c>Set(name, null)</c> gives the compiler no type for T and does not
/// compile), a stored JSON null reads as absent, and an absent field and a removed one read alike.
/// </para>
/// <para>
/// A whole-entity write (insert, update, upsert, InsertMany, graph save) replaces the stored object with this bag, so a
/// field another writer changed since the entity was read is overwritten (last writer wins, unless the entity has a
/// [Version]); change one field without that with <c>Query().SetCustomField</c> and <c>RemoveCustomField</c>. The bag
/// is not thread-safe, as an entity is not.
/// </para>
/// </summary>
public sealed class CustomFields
{
    private readonly Dictionary<string, JsonLiteValue> _members = new(StringComparer.Ordinal);

    /// <summary>An empty bag.</summary>
    public CustomFields()
    {
    }

    /// <summary>The number of fields, those another tool stored under a name outside the grammar included.</summary>
    public int Count => _members.Count;

    /// <summary>
    /// The names of the fields in the order the stored object keeps them (shorter names first, then ordinal), whatever
    /// order they were set in, so both providers and both readers agree.
    /// </summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            var names = new List<string>(_members.Keys);
            names.Sort(StoredOrder.Instance);
            return names;
        }
    }

    /// <summary>True when the field is set (a field removed, or stored as JSON null, is not).</summary>
    public bool Contains(string name) => _members.ContainsKey(CustomFieldNames.Require(name));

    /// <summary>
    /// The value of a field as T; a <see cref="CustomFieldException"/> when it is absent, of another JSON kind or does
    /// not fit T.
    /// </summary>
    public T Get<T>(string name)
    {
        CustomFieldNames.Require(name);
        if (!CustomFieldValues.IsSupported<T>()) throw CustomFieldValues.Unsupported<T>(name);
        if (!_members.TryGetValue(name, out var stored))
            throw new CustomFieldException(name, CustomFieldValues.TypeName<T>(), "absent", "the field is not set");
        if (CustomFieldValues.TryRead<T>(stored, out var value)) return value;
        throw new CustomFieldException(
            name, CustomFieldValues.TypeName<T>(), CustomFieldValues.KindName(stored.Kind),
            stored.Kind == JsonLiteKind.Number
                ? "the stored number does not fit the type"
                : "the stored value is not a " + CustomFieldValues.TypeName<T>());
    }

    /// <summary>
    /// The value of a field as T; false when it is absent, of another JSON kind or does not fit T. An unsupported T
    /// still throws.
    /// </summary>
    public bool TryGet<T>(string name, out T value)
    {
        CustomFieldNames.Require(name);
        if (!CustomFieldValues.IsSupported<T>()) throw CustomFieldValues.Unsupported<T>(name);
        if (_members.TryGetValue(name, out var stored) && CustomFieldValues.TryRead<T>(stored, out var read))
        {
            value = read;
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>
    /// Sets a field; null (or JsonLiteValue.Null) removes it, written <c>Set&lt;string&gt;(name, null)</c> because a
    /// bare null gives the compiler no T (or use <see cref="Remove"/>). Returns this bag so calls chain.
    /// </summary>
    public CustomFields Set<T>(string name, T? value)
    {
        CustomFieldNames.Require(name);
        var json = CustomFieldValues.Write(name, value);
        if (json is null) _members.Remove(name);
        else _members[name] = json;
        return this;
    }

    /// <summary>Removes a field; false when it was not set.</summary>
    public bool Remove(string name) => _members.Remove(CustomFieldNames.Require(name));

    /// <summary>
    /// The bag read from the stored column text. The call of the generated mapping code, not an application's.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static CustomFields FromStorage(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var document = JsonLiteValue.Parse(json);
        if (!document.TryGetObject(out var members))
            throw new CustomFieldException(
                "(the custom fields column)", "object", CustomFieldValues.KindName(document.Kind),
                "the stored value is not a JSON object");
        var bag = new CustomFields();
        foreach (var member in members)
            if (member.Value.IsNull) bag._members.Remove(member.Key);
            else bag._members[member.Key] = member.Value;
        return bag;
    }

    /// <summary>
    /// The value of a whole-entity write: the stored document of the bag, the empty object for a null bag. Called by
    /// the generated code.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Jsonb Document(CustomFields? bag) => Jsonb.FromStorage(bag is null ? "{}" : bag.ToStorage());

    /// <summary>
    /// The writer the descriptor registers, so a bag passed to Set or a Row is written as its document.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Func<object, string> Writer { get; } = static value => value is CustomFields bag
        ? bag.ToStorage()
        : throw new ArgumentException(
            "a custom fields value must be a CustomFields or a Jsonb, not a " + value.GetType().Name + ".",
            nameof(value));

    private string ToStorage()
    {
        var members = new List<KeyValuePair<string, JsonLiteValue?>>(_members.Count);
        foreach (var name in Names) members.Add(new KeyValuePair<string, JsonLiteValue?>(name, _members[name]));
        return JsonLiteValue.Object(members).ToJsonString();
    }

    private sealed class StoredOrder : IComparer<string>
    {
        internal static readonly StoredOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            var byLength = Encoding.UTF8.GetByteCount(x!).CompareTo(Encoding.UTF8.GetByteCount(y!));
            return byLength != 0 ? byLength : string.CompareOrdinal(x, y);
        }
    }
}
