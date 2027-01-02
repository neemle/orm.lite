using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The incremental generator of the entities. It wires the pipeline together: the EntityReader reads each table and
/// view type into an entity model (compared by value, so an edit that does not change a model does not regenerate),
/// the models are ordered and given their tenant, and the EntityEmitter reports and writes the one generated file.
/// This type also holds the entity model records that the reading, the reporting and the emitting share.
/// </summary>
[Generator]
public sealed class OrmGenerator : IIncrementalGenerator
{
    private const string DefaultTenantProperty = "build_property.OrmLiteDefaultTenant";

    /// <summary>
    /// Set by the package's build target to "true" when a Neemle.JsonLite analyzer is given to the compiler and to
    /// "false" when none is (ORML-395). Absent in every compilation the package's targets did not run for.
    /// </summary>
    private const string JsonLiteGeneratorProperty = "build_property.OrmLiteJsonLiteGenerator";

    /// <summary>Tracking names of the per-entity steps; tests read them to see whether an edit regenerated.</summary>
    public const string TablesStep = "OrmLiteTables";

    public const string ViewsStep = "OrmLiteViews";

    public const string JsonbClrTypeName = "Neemle.OrmLite.Jsonb";

    internal const string DefaultTenant = "TenantId";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var asmToken = context.CompilationProvider.Select(static (c, _) => AsmToken(c));
        var inputs = ReadInputs(context, reportIssues: true);
        context.RegisterSourceOutput(inputs.Combine(asmToken), static (spc, pair) => GeneratorGuard.Run(
            spc, nameof(OrmGenerator),
            () => EntityEmitter.EmitEntities(spc, pair.Left.Entities, pair.Right, pair.Left.Providers)));
    }

    internal static IncrementalValueProvider<(ImmutableArray<Entity> Entities, ProviderSet Providers)> ReadInputs(
        IncrementalGeneratorInitializationContext context, bool reportIssues)
    {
        var defaultTenant = context.AnalyzerConfigOptionsProvider.Select(static (p, _) =>
            p.GlobalOptions.TryGetValue(DefaultTenantProperty, out var value) ? (value ?? "").Trim() : "");
        var historyOption = context.AnalyzerConfigOptionsProvider.Select(static (p, _) =>
            RowHistoryModes.Read(p.GlobalOptions.TryGetValue(RowHistoryModes.Property, out var value) ? value : null))
            .WithTrackingName(RowHistoryModes.OptionStep);
        var providers = context.AnalyzerConfigOptionsProvider.Combine(context.AdditionalTextsProvider.Collect())
            .Select(static (pair, ct) => CapabilityManifest.Read(pair.Left, pair.Right, ct));
        var mappings = ReadMappings(context, reportIssues);
        if (reportIssues)
        {
            var jsonLite = context.AnalyzerConfigOptionsProvider.Select(static (p, _) =>
                p.GlobalOptions.TryGetValue(JsonLiteGeneratorProperty, out var value) ? value : null);
            context.RegisterSourceOutput(defaultTenant, static (spc, value) =>
                SoftDeleteDiagnostics.ReportDefaultTenant(spc, value));
            context.RegisterSourceOutput(historyOption, static (spc, option) =>
                SoftDeleteDiagnostics.ReportHistoryOption(spc, option));
            context.RegisterSourceOutput(providers, static (spc, set) =>
                CapabilityDiagnostics.ReportProviders(spc, set));
            context.RegisterSourceOutput(mappings.Combine(jsonLite), static (spc, pair) =>
                JsonLiteDiagnostics.Report(spc, pair.Left, pair.Right));
        }

        return mappings.Combine(defaultTenant)
            .Select(static (pair, _) => DefaultTenants.Resolve(pair.Left, pair.Right))
            .Combine(historyOption)
            .Select(static (pair, _) => RowHistoryModes.Resolve(pair.Left, pair.Right))
            .WithTrackingName(RowHistoryModes.ResolvedStep)
            .Combine(providers);
    }

    private static IncrementalValueProvider<ImmutableArray<Entity>> ReadMappings(
        IncrementalGeneratorInitializationContext context, bool reportIssues)
    {
        var tables = context.SyntaxProvider
            .ForAttributeWithMetadataName("Neemle.OrmLite.TableAttribute",
                static (n, _) => IsEntityDeclaration(n),
                static (ctx, _) => EntityReader.ReadEntity((INamedTypeSymbol)ctx.TargetSymbol, false))
            .WithTrackingName(TablesStep)
            .Collect();
        var views = context.SyntaxProvider
            .ForAttributeWithMetadataName("Neemle.OrmLite.ViewAttribute",
                static (n, _) => IsEntityDeclaration(n),
                static (ctx, _) => EntityReader.ReadEntity((INamedTypeSymbol)ctx.TargetSymbol, true))
            .WithTrackingName(ViewsStep)
            .Collect();
        var families = SingleTableReader.Families(context);
        var externals = ExternalMappingReader.Mappings(context);
        var entities = tables.Combine(views).Combine(families.Combine(externals))
            .Select(static (pair, _) => EntityOrder.Of(SingleTableReader.WithoutRefusedRelationships(
                pair.Left.Left.AddRange(pair.Left.Right).AddRange(pair.Right.Left.Entities)
                    .AddRange(pair.Right.Right.Entities))));
        if (reportIssues)
        {
            context.RegisterSourceOutput(families, static (spc, f) => MappingDiagnostics.Report(spc, f.Issues));
            context.RegisterSourceOutput(externals, static (spc, f) => MappingDiagnostics.Report(spc, f.Issues));
        }
        return entities;
    }

    internal static string AsmToken(Compilation c)
    {
        var name = c.AssemblyName ?? "Application";
        var sb = new StringBuilder();
        foreach (var ch in name) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        var s = sb.Length == 0 ? "App" : sb.ToString();
        if (char.IsDigit(s[0])) s = "_" + s;
        return char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    internal static bool Dropped(Entity e) => e.IsStatic || e.NameIssue is not null;

    internal static bool Refused(Entity e) => !e.IsView && e.Props.Count(p => p.IsKey) > 1;

    internal static Prop? FirstKey(Entity e) => e.Props.FirstOrDefault(p => p.IsKey);

    internal static bool KeyedApiWithheld(Entity e) =>
        Refused(e) || !e.LostKeys.IsDefaultOrEmpty || WriteModel.LoneOrder(e);

    /// <summary>
    /// A declaration an entity may have: a class or a record class (a record struct is no entity). Ordinary entities and
    /// single-table families are discovered with this one predicate.
    /// </summary>
    internal static bool IsEntityDeclaration(SyntaxNode node) =>
        node is ClassDeclarationSyntax
        || (node is RecordDeclarationSyntax
            && node.RawKind == (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.RecordDeclaration);

    internal sealed record SoftDeclaration(
        string TenantName, bool TenantDeclared, string DefaultName, bool Platform, Prop? TenantProp,
        EquatableArray<string> UnversionedColumns, EquatableArray<string> UnknownUnversioned, Location Location,
        string? LabelName, Prop? LabelProp, EquatableArray<string> OwnerColumns, EquatableArray<string> UnknownOwners,
        EquatableArray<string> PinnedColumns, EquatableArray<string> UnknownPinned,
        EquatableArray<string> StatusColumns, EquatableArray<string> UnknownStatus,
        EquatableArray<string> StatusPinnedOverlap, int? DeclaredHistory)
    {
        public HistoryMode Mode { get; init; } = HistoryMode.Off;

        public bool ModeExplicit { get; init; }

        public int? UndefinedHistory { get; init; }
    }
    internal sealed record Entity(
        string Type, string Table, EquatableArray<Prop> Props, EquatableArray<IndexDef> Indexes,
        EquatableArray<Relation> Relations, EquatableArray<Collection> Collections,
        EquatableArray<ManyToMany> ManyToMany, bool Managed, EquatableArray<Unmapped> Unmapped,
        string? SoftDeleteColumn, SoftDeleteIssue? SoftDeleteIssue, SoftDeclaration? Soft, string Access,
        bool IsView = false, Location? Location = null, EquatableArray<MemberIssue> MemberIssues = default,
        string? TypeIssue = null, string? RequiredMissing = null, EquatableArray<string> LostKeys = default,
        EquatableArray<string> ExcludedMembers = default, bool IsStatic = false)
    {
        public PolicyMetadata? LoadingPolicy { get; init; }

        public bool IsMaterialized { get; init; }

        public GraphSave.SaveSafetyFacts? SaveSafety { get; init; }

        public Orphans.OrphanSafetyFacts? OrphanSafety { get; init; }

        public EquatableArray<OneToOneIntent> OneToOneIntents { get; init; } = default;

        public EquatableArray<OneToOneModel> OneToOnePairs { get; init; } = default;

        public EquatableArray<ForeignKeyIntent> ForeignKeyIntents { get; init; } = default;

        public EquatableArray<ForeignKeyModel> ForeignKeys { get; init; } = default;

        public EquatableArray<CalculatedProp> Calculated { get; init; } = default;

        public string Full { get; init; } = "";

        public string? NameIssue { get; init; }

        public EquatableArray<MappingIssue> MappingIssues { get; init; } = default;

        /// <summary>The [JsonColumn] properties that became columns, in declaration order (ORML-395).</summary>
        public EquatableArray<JsonSite> JsonSites { get; init; } = default;

        public Family? Family { get; init; }

        public ExternalMarker? Marker { get; init; }

        /// <summary>Every property marked [Version], mapped or not (ORML-121).</summary>
        public EquatableArray<string> VersionMarks { get; init; } = default;

        /// <summary>Every property marked [DatabaseGenerated], mapped or not (ORML-120).</summary>
        public EquatableArray<string> GeneratedMarks { get; init; } = default;
    }
    internal sealed record ExternalMarker(string Namespace, string Name);
    internal sealed record Composed(EquatableArray<Entity> Entities, EquatableArray<MappingIssue> Issues);
    internal sealed record ExternalShape(string Table, EquatableArray<ExternalColumn> Columns)
    {
        internal ExternalColumn? Of(string property) => Columns.FirstOrDefault(c => c.Property == property);
    }
    internal sealed record ExternalColumn(string Property, string Column, bool Key);
    internal sealed record Family(string Column, string? Value, EquatableArray<FamilyMember> Members);
    internal sealed record FamilyMember(string Value, string Type, string Full);
    internal sealed record MappingIssue(string Id, string Message, Location Location);
    internal sealed record JsonSite(string Property, Location Location);
    internal sealed record EmbeddedLeaf(
        string Container, string Leaf, string ContainerFull, bool ContainerNullable, bool LeafNullable);
    internal sealed record CalculatedProp(Prop Property, string SourceProperty);
    internal sealed record Unmapped(string Property, string TypeName, Location Location, string Note = "");
    internal sealed record SoftDeleteIssue(string Property, string Reason, Location Location);
    internal sealed record Relation(string Nav, string TargetType, string FkProp, bool FkNullable)
    {
        public string TargetFull { get; init; } = "";

        /// <summary>The target declares more than one [Key], wherever it is declared (ORML-119).</summary>
        public bool TargetSeveralKeys { get; init; }

        public string? FkCs { get; init; }

        public bool FkValue { get; init; }
    }
    internal sealed record Collection(string Nav, string ChildType, string InverseFk, string ParentKey)
    {
        public string ChildFull { get; init; } = "";

        /// <summary>The child declares more than one [Key], wherever it is declared (ORML-119).</summary>
        public bool ChildSeveralKeys { get; init; }
    }
    internal sealed record ManyToMany(
        string Nav, string OtherType, string OtherFull, string OtherTable, string OtherKeyCol, string OtherKeyCs,
        string JoinTable, string ThisKey, string OtherKey, string? OtherSoftColumn)
    {
        /// <summary>The other end declares more than one [Key], wherever it is declared (ORML-119).</summary>
        public bool OtherSeveralKeys { get; init; }
    }
    internal sealed record Prop(
        string Name, string Column, string Type, string Read, bool IsKey, bool Nullable, string Cs, int Precision = 0,
        int Scale = 0, bool KeyByName = false, bool InInit = false, bool NullableValue = false)
    {
        public EmbeddedLeaf? Embedded { get; init; }

        public string? Variant { get; init; }

        /// <summary>The [Key(Order = n)] position, 0 when not given (ORML-119).</summary>
        public int KeyOrder { get; init; }

        /// <summary>[DatabaseGenerated] on the property (ORML-120).</summary>
        public bool Generated { get; init; }

        /// <summary>[Version] on the property (ORML-121).</summary>
        public bool Version { get; init; }

        /// <summary>The setter is init-only, so the generated code cannot assign it after construction.</summary>
        public bool InitOnly { get; init; }

        /// <summary>The type a [JsonColumn] property is read and written as.</summary>
        public JsonTypeShape? JsonType { get; init; }
    }
    internal sealed record MemberIssue(string Member, string Reason, Location Location);
    internal sealed record ChildGuard(
        HashSet<string> Dropped,
        HashSet<(string Type, string Member)> Excluded,
        HashSet<(string Entity, string Nav)> Blocked);
    internal sealed record EmitScope(HashSet<string> AllTables, HashSet<string> Refused, ChildGuard Guard);
    internal sealed record TermDef(string Column, bool Descending, int Nulls, string? Collation, bool Lower);
    internal sealed record CondDef(string Column, string Op, string Kind, string Value);
    internal sealed record IndexDef(
        string Name, EquatableArray<TermDef> Terms, bool Unique, bool LiveOnly, bool ExplicitName, Location? Location,
        EquatableArray<CondDef> Filter, EquatableArray<string> Problems)
    {
        internal ImmutableArray<string> Columns => [.. Terms.Select(t => t.Column)];

        internal bool IsPlain =>
            Filter.IsEmpty && Terms.All(t => !t.Descending && t.Nulls == 0 && t.Collation is null && !t.Lower);
    }
}
