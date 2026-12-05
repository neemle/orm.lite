using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using ManyToMany = Neemle.OrmLite.Generator.OrmGenerator.ManyToMany;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;
using Unmapped = Neemle.OrmLite.Generator.OrmGenerator.Unmapped;
using static Neemle.OrmLite.Generator.SymbolFacts;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The collection pass of the entity reading: it looks at each property of an entity once and sorts it into a column,
/// a navigation to a parent, a collection of children, a many-to-many link, an unmapped property or a member that the
/// generated code cannot handle. The lists it fills are resolved against each other afterwards by the EntityReader.
/// </summary>
internal sealed class EntityScan
{
    private const string TableAttribute = "Neemle.OrmLite.TableAttribute";

    /// <param name="home">The assembly the generated code is compiled into when it is not the type's own (an external
    /// mapping of a referenced model); accessibility is judged from there.</param>
    public EntityScan(INamedTypeSymbol type, bool view, bool setsRequired, IAssemblySymbol? home = null)
    {
        Type = type;
        View = view;
        SetsRequired = setsRequired;
        Found = new Findings(home ?? type.ContainingAssembly);
    }

    public INamedTypeSymbol Type { get; }

    public bool View { get; }

    public bool SetsRequired { get; }

    public Findings Found { get; }

    public List<Prop> Props { get; } = new();

    public List<IPropertySymbol> Calculated { get; } = new();

    public List<Unmapped> UnmappedProps { get; } = new();

    public List<(Prop Prop, AttributeData Attribute)> OnProperties { get; } = new();

    public List<NavRef> Navs { get; } = new();

    public List<(string Nav, INamedTypeSymbol Child, string InvFk)> Collections { get; } = new();

    public List<ManyToMany> Links { get; } = new();

    public List<OrmGenerator.MappingIssue> MappingIssues { get; } = new();

    /// <summary>The [JsonColumn] properties that became columns, in declaration order (ORML-395).</summary>
    public List<OrmGenerator.JsonSite> JsonSites { get; } = new();

    /// <summary>The [ExternalMapping] columns of a model read from outside it; null for an attributed entity.</summary>
    public OrmGenerator.ExternalShape? External { get; init; }

    /// <summary>A navigation to a parent entity, waiting for its foreign key to be found among the columns.</summary>
    internal sealed record NavRef(string Nav, INamedTypeSymbol Target, string Fk, string? Issue, Location Location);

    /// <summary>The properties marked [Version] (ORML-121), mapped or not, so a mark on an excluded one is reported.</summary>
    public List<string> VersionMarks { get; } = new();

    /// <summary>The properties marked [DatabaseGenerated] (ORML-120), mapped or not.</summary>
    public List<string> GeneratedMarks { get; } = new();

    /// <summary>
    /// Keeps the write marks of a property, mapped or not. An indexer only goes through here (it is never a column),
    /// so a mark on it reaches WriteModel and is refused instead of vanishing (fresh §803 pass 2, R2-F1).
    /// </summary>
    public void Mark(IPropertySymbol m)
    {
        if (HasAttr(m, VersionAttribute)) VersionMarks.Add(m.Name);
        if (HasAttr(m, DatabaseGeneratedAttribute)) GeneratedMarks.Add(m.Name);
    }

    /// <summary>Sorts one property into the list that it belongs to, or leaves it out.</summary>
    public void Visit(IPropertySymbol m)
    {
        if (External is not null && External.Of(m.Name) is null) return;
        Mark(m);
        if (CustomFieldsBinding.IsType(m.Type)) { CustomFieldsBinding.Visit(this, m); return; }
        if (OneToOneReader.Explicit(m)) { OneToOneReader.Visit(this, m); return; }
        if (HasAttr(m, "Neemle.OrmLite.CalculatedLowerAttribute")) { Calculated.Add(m); return; }
        if (!AccessRules.IsMappable(m)) { Found.Exclude(m, KeyLoss.ReasonOf(m), true); return; }
        if (HasAttr(m, "Neemle.OrmLite.NotAColumnAttribute")) return;
        if (HasAttr(m, EmbeddedReader.Attribute)) { EmbeddedReader.Visit(this, m); return; }
        if (HasAttr(m, JsonCodecBinding.AttributeName))
        {
            if (IsUnresolved(m.Type)) return;
            var type = JsonCodecBinding.TypeArgument(m.Type);
            if (JsonCodecBinding.IsScalar(type))
            {
                MappingIssues.Add(new OrmGenerator.MappingIssue(JsonCodecBinding.ScalarId,
                    "[JsonColumn] property '" + Type.Name + "." + m.Name + "' holds a single value of type '" + type.ToDisplayString()
                    + "'. A JSON column holds a JSON document: a record, a class, a struct, a list, a dictionary, an enum or a "
                    + "JsonLiteValue (the shapes Neemle.JsonLite writes); a single number, boolean, character, string, date, time "
                    + "or Guid belongs in a plain column. Remove [JsonColumn] to store it in a plain column, or wrap it "
                    + "in a record.", LocationOf(m)));
                return;
            }
            // JsonLite carries the codec of JsonLiteValue in its runtime assembly, so such a column needs no generator.
            var full = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (full != "global::Neemle.JsonLite.JsonLiteValue")
                JsonSites.Add(new OrmGenerator.JsonSite(m.Name, LocationOf(m)));
            AddColumn(m, (JsonCodecBinding.ReadKind, "Json", full), JsonTypeShape.Of(type));
            return;
        }
        var reference = FirstAttr(m, "Neemle.OrmLite.ReferenceAttribute");
        if (CollectionShape.EntityElementOf(m.Type) is { } child) { AddCollection(m, child, reference); return; }
        if (CollectionShape.Refusal(m.Type, reference is not null) is { } refusal) { Found.Exclude(m, refusal, KeyLoss.IsKey(m)); return; }
        if (m.Type is INamedTypeSymbol target && (reference is not null || HasAttr(target, TableAttribute)))
        {
            AddNavigation(m, target, reference);
            return;
        }
        if (IsUnresolved(m.Type)) return;
        AddColumn(m);
    }

    private static string ReferenceName(AttributeData? reference, string fallback) =>
        (reference is { ConstructorArguments.Length: > 0 } ? reference.ConstructorArguments[0].Value as string : null)
        ?? fallback;

    private void AddCollection(IPropertySymbol m, INamedTypeSymbol child, AttributeData? reference)
    {
        if (Found.Exclude(m, AccessRules.NavigationIssue(m, View, Found.Home))) return;
        var link = FirstAttr(m, "Neemle.OrmLite.ManyToManyAttribute");
        if (link is { ConstructorArguments.Length: >= 3 })
            Links.Add(ManyToManyOf(m, child, link));
        else
            Collections.Add((m.Name, child, ReferenceName(reference, Type.Name + "Id")));
    }

    private void AddNavigation(IPropertySymbol m, INamedTypeSymbol target, AttributeData? reference)
    {
        var fkName = ReferenceName(reference, m.Name + "Id");
        Navs.Add(new NavRef(m.Name, target, fkName, AccessRules.NavigationIssue(m, View, Found.Home), LocationOf(m)));
    }

    /// <summary>A CustomFields property that passed CustomFieldsBinding's placement rules becomes its one JSON column.</summary>
    internal void AddCustomFieldsColumn(IPropertySymbol m) => AddColumn(m, CustomFieldsBinding.Shape);

    private void AddColumn(IPropertySymbol m)
    {
        var classified = ColumnTypes.Classify(m.Type);
        if (classified is null)
        {
            AddUnmapped(m);
            return;
        }
        AddColumn(m, classified.Value);
    }

    private void AddColumn(IPropertySymbol m, (string read, string type, string cs) shape, JsonTypeShape? json = null)
    {
        var declared = ReadColumn(m, shape);
        if (declared is null) return;
        if (json is not null) declared = declared with { JsonType = json };
        Props.Add(declared);
        foreach (var index in AttrsOf(m, IndexReader.IndexAttributeName))
            OnProperties.Add((declared, index));
    }

    private void AddUnmapped(IPropertySymbol m)
    {
        UnmappedProps.Add(
            new Unmapped(m.Name, m.Type.ToDisplayString(), LocationOf(m), UnmappedNote.Of(m, SetsRequired)));
        if (KeyLoss.IsKey(m)) Found.LostKeys.Add(m.Name);
    }

    /// <summary>
    /// Whether a property is the key and whether it said so itself: it is marked [Key] (or keyed by the external
    /// mapping), or, by convention, it is the property named Id of an entity without an external mapping.
    /// </summary>
    internal (bool Marked, bool IsKey) KeyOf(IPropertySymbol m)
    {
        var marked = External?.Of(m.Name)?.Key ?? HasAttr(m, "Neemle.OrmLite.KeyAttribute");
        return (marked, marked || (External is null && m.Name == "Id"));
    }

    private Prop? ReadColumn(IPropertySymbol m, (string read, string type, string cs) shape)
    {
        var (read, type, cs) = shape;
        var external = External?.Of(m.Name);
        var (keyed, isKey) = KeyOf(m);
        if (Found.Exclude(m, AccessRules.ColumnIssue(m, View, Found.Home), isKey)) return null;
        var (precision, scale) = NumericShape(m);
        var inInit = m.SetMethod!.IsInitOnly || (m.IsRequired && !SetsRequired);
        return new Prop(
            m.Name, external?.Column ?? ColumnOf(m), type, read, isKey, IsNullable(m), cs, precision, scale,
            isKey && !keyed, inInit, NavigationFacts.IsNullableValue(m))
        {
            KeyOrder = FirstAttr(m, "Neemle.OrmLite.KeyAttribute") is { } key ? NamedInt(key, "Order") : 0,
            Generated = HasAttr(m, DatabaseGeneratedAttribute),
            Version = HasAttr(m, VersionAttribute),
            InitOnly = m.SetMethod!.IsInitOnly,
        };
    }

    private static ManyToMany ManyToManyOf(IPropertySymbol m, INamedTypeSymbol child, AttributeData attribute)
    {
        var (oTable, oKeyCol, oKeyCs, oFull) = EntityMeta(child);
        var args = attribute.ConstructorArguments;
        return new ManyToMany(m.Name, child.Name, oFull, oTable, oKeyCol, oKeyCs,
            args[0].Value as string ?? "", args[1].Value as string ?? "", args[2].Value as string ?? "",
            SoftDeleteReader.SoftColumnOf(child)) { OtherSeveralKeys = SeveralKeys(child) };
    }

    private static (string Table, string KeyCol, string KeyCs, string Full) EntityMeta(INamedTypeSymbol t)
    {
        var table = AttrArg(t, TableAttribute) ?? Snake(t.Name);
        var members = PropertiesOf(t);
        var keyProp = members.FirstOrDefault(IsMappedKey)
                      ?? members.FirstOrDefault(p => p.Name == "Id" && !HasAttr(p, "Neemle.OrmLite.NotAColumnAttribute")
                                                  && IsScalarColumn(p));
        var keyCol = keyProp is null ? "id" : ColumnOf(keyProp);
        var keyCs = keyProp is null
            ? "global::System.Guid"
            : (ColumnTypes.Classify(keyProp.Type)?.cs ?? "global::System.Guid");
        return (table, keyCol, keyCs, FullNameOf(t));
    }
}
