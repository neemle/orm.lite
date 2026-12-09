# Build properties

[Documentation](README.md)

Set these MSBuild properties in a C# project’s `.csproj` file. For database connection settings, see
[Configuration](configuration.md).

| Property | Default | What it controls |
| --- | --- | --- |
| [`OrmLiteActorSetting`](#postgresql-actor-setting) | `ormlite.actor` | PostgreSQL setting used to identify the acting user. |
| [`OrmLiteDefaultTenant`](#default-tenant-property) | `TenantId` | Tenant property for soft-delete entities without an explicit tenant mapping. |
| [`OrmLiteRowHistory`](#row-history-mode-property) | `Trigger` | Row history mode of the `[SoftDelete]` entities that do not declare `History`; only `Trigger` is available in this release. |
| [`JsonLiteRootAttributes`](#json-columns) | (none; the library adds its own) | Roots Neemle.JsonLite generates codecs for; keep your own, the library adds `[JsonColumn]`. |
| [`OrmLiteProviders`](#provider-capability-checks) | Providers referenced by the project | Provider capabilities the analyzer checks at build time. |
| [`OrmLiteRegisterProviders`](#provider-registration) | Automatic in C# projects | Whether the build emits provider registration. |

## Example project settings

Add this property group inside the existing `<Project>` element. This example assumes the project references both
provider packages.

```xml
<PropertyGroup>
  <OrmLiteActorSetting>myapp.actor</OrmLiteActorSetting>
  <OrmLiteDefaultTenant>WorkspaceId</OrmLiteDefaultTenant>
  <OrmLiteProviders>postgres;sqlite</OrmLiteProviders>
</PropertyGroup>
```

## PostgreSQL actor setting

Use a lowercase `prefix.name`, such as `myapp.actor`. Each part must start with a letter and contain at most 31
letters, digits, or underscores. The generated initializer registers the setting when the assembly starts. An invalid value raises [`ORMLITE032`](generator-diagnostics.md#build-configuration).

The initializer and automatic provider registration are generated for C# projects. Setting
`OrmLiteActorSetting` in an F# or Visual Basic project raises [`ORMLITE033`](generator-diagnostics.md#build-configuration). Call
`OrmLiteSettings.UseActorSetting("myapp.actor")` during application startup in those languages.

## Default tenant property

Use a valid C# identifier for the mapped tenant property. The generator uses it when a soft-delete entity has no
explicit tenant mapping. A bad identifier raises [`ORMLITE014`](generator-diagnostics.md#build-configuration).

## Row history mode property

`OrmLiteRowHistory` names the row history mode of every `[SoftDelete]` entity of the project that does not write `History = ...` on its attribute: one of the `RowHistoryMode` names `Off`, `Orm` or `Trigger`, compared without regard to case, with spaces and tabs around it ignored. An empty value is the same as no value. An entity's own `History` wins over the property; with neither, the mode is `Trigger`. In this release `Trigger` is the only mode that builds: `Off` and `Orm`, from the property or from the attribute, are refused at build with [`ORMLITE066`](generator-diagnostics.md#soft-delete), so the property can say `Trigger` and nothing else that builds. A value that is none of the three names fails the build with [`ORMLITE064`](generator-diagnostics.md#build-configuration) before the compiler's configuration file is written; the message shows the first 64 characters, every character outside letters, digits, `_`, `.` and `,` as `?`. See [Row history](row-history.md#history-modes).

## JSON columns

Nothing to set. A [`[JsonColumn]` property](entities.md#json-columns-as-typed-properties) is read and written through
[Neemle.JsonLite](https://github.com/neemle/json.lite), which the `Neemle.OrmLite` package depends on. The package's
build assets add `Neemle.OrmLite.JsonColumnAttribute` to JsonLite's `JsonLiteRootAttributes`, so JsonLite generates the
codec of every `[JsonColumn]` property type at build time, and the generated code calls `Neemle.JsonLite.JsonCodec`. A
`[JsonColumn]` type JsonLite cannot write is JsonLite's own build error (`JSONLITE001` to `JSONLITE008`), not an
`ORMLITE` one.

The dependency is a floor: the package states `Neemle.JsonLite` 0.1.1 or higher and no upper bound, and
`scripts/PackCheck.cs` refuses a bracketed range or an exact pin in the packed nuspec. NuGet restores the lowest version
that satisfies a floor, so you get the version the property `OrmLiteJsonLiteVersion` in `Directory.Build.props` names unless
your project, or another package, asks for a higher one; a higher one is accepted, and what it can change for you is the
`JsonCodec` facade the generated code calls, the root attribute contract described here, the types JsonLite can write with its
`JSONLITE001` to `JSONLITE008` diagnostics, and the text of a stored document. The library raises the floor by changing that one
property, and the packed nuspec follows; a direct reference of yours to a lower version then fails restore with `NU1605`.

JsonLite's generator and runtime reach every consumer of `Neemle.OrmLite`, also a project with no `[JsonColumn]`:
`Neemle.OrmLite.Runtime` itself references JsonLite, and there is no package-level switch for the generator (the one way
to run without it is the project target described below). Measured on the packed library (.NET SDK 10.0.100, 8 cores, three
clean `--no-incremental` Release builds of a one-entity consumer with no `[JsonColumn]`, with the generator loaded and with it
removed): a library consumer averaged 6.1 s and 5.1 s, an executable consumer 4.9 s and 5.8 s, so the difference is smaller
than the spread between runs of one variant and points in opposite directions; the consumer's `bin` and `obj` differ by one
byte (the build property `OrmLiteJsonLiteGenerator`, `true` or `false`). JsonLite brings 40,448 bytes of runtime assembly
(copied to an executable's output) and 102,912 bytes of analyzer assemblies that exist in the build only.

If you set `JsonLiteRootAttributes` yourself (for your own root attributes), keep doing so: your roots are kept and
the library's is added once, wherever you set it (the project file, a props file or the command line). The list is
rewritten with `,` between roots when it reaches the generator, because a `;` list is cut at its first entry when the
compiler reads it (this holds for your own list too). Any separator works in your project file: `;`, `,`, a space, a tab,
a line break, or any run of them, so a list spread over several lines is fine; a root you list twice is kept once. Roots are compared without regard to case and the first spelling is kept, so two roots
that differ only in case collapse to one, and a mis-cased spelling of the library's own root counts as the library's root. JsonLite's other
build properties (naming policy, enum style, the name and ignore attributes) apply to `[JsonColumn]` types as to any
other.

The list is checked as text before anything uses it. Each root must be a type name as JsonLite matches it: identifiers
(a letter or `_` first, then letters, digits or `_`) joined by `.`, with `+` between a type and the type nested in it
and the arity suffix of a generic attribute (a backtick and ASCII digits, `` `1 ``), for example `Company.Product.JsonRootAttribute`. Anything else
fails the build with [`ORMLITE061`](generator-diagnostics.md#build-configuration), before the list is written to the
editorconfig file: a `%` (an escape such as `%250A` is not decoded), a wildcard (`*` or `?`), an item reference (`@(`),
a `$`, a quote, a backslash, a control character other than white space, and any other punctuation. The message shows
the first 64 characters of the list after its separators are collapsed to `,`, with every character that is not a
letter, a digit, `_`, `.` or `,` replaced by `?`, so it never carries the value itself. A list that used to pass with such
punctuation now fails the build, which is the change.

An identifier here is `[\p{L}_][\p{L}\p{Nd}_]*` per segment: letters of any script, decimal digits and `_`. A C# name
that uses a character of another category (a letter number such as a Roman numeral, a combining mark, a connector punctuation
other than `_`, a formatting character) is legal C# and is refused here, as is a `\u0041` escape; it is not a
spelling JsonLite's roots are written with in practice. Only `JsonLiteRootAttributes` is checked: the other build
properties are written to the compiler's configuration as they are.

The build property `OrmLiteJsonCodec`, which an unreleased build of this library read, is gone, with `ORMLITE044` and
`ORMLITE045`; a project that still sets it is not affected, the value is ignored.

If JsonLite's generator is not loaded (the compiler is given no `Neemle.JsonLite` analyzer, which happens when something
in the project removes it from the analyzers), no codec is generated and the first read or write of a `[JsonColumn]`
type throws JsonLite's `InvalidOperationException` ("No json.lite codec is registered for T"). The package's build
assets tell the library's generator whether the analyzer is given (the build property `OrmLiteJsonLiteGenerator`, set by
the package's targets: do not set it; the target also counts an analyzer given by path whose file is
`Neemle.JsonLite.Generator`, which is trusted by its name and is not loaded to check it), and the generator reports
[`ORMLITE062`](generator-diagnostics.md#build-configuration), a warning, once per compilation at the first `[JsonColumn]`
property. It is a warning because JsonLite lets you register a codec by hand. Excluding `analyzers` on your own
reference to `Neemle.JsonLite` does not trigger it and does not unload the generator: the analyzer reaches the compiler
through `Neemle.OrmLite`'s own dependency. The value is taken when the package's target runs, before the compiler's
configuration file is written; a project target that removes the analyzer later (for example with
`BeforeTargets="CoreCompile"`) is not seen and gets no warning. A project whose `[JsonColumn]` properties are all
`Neemle.JsonLite.JsonLiteValue` is not warned, because that codec is in JsonLite's runtime assembly and needs no
generator. A project that wants to silence a report it knows to be false uses `<NoWarn>$(NoWarn);ORMLITE062</NoWarn>`.

One more silent case is documented, not diagnosed (the same before this warning existed): a direct `Neemle.JsonLite`
reference whose `ExcludeAssets` contains `buildTransitive` removes JsonLite's own build properties, so its generator
sees no root, and the build ends with exit 0, no codec and no `ORMLITE062`, because the generator is loaded. The first
read or write of a `[JsonColumn]` value then throws JsonLite's `InvalidOperationException`.

Two limits are documented, not diagnosed. The library's generator is C# only, so a Visual Basic or F# project gets no
generated mapping at all (and so no `[JsonColumn]` mapping); `ORMLITE033` is the one build message for such a project,
and only for the actor setting. A null value of a `[JsonColumn]` property that is not declared nullable is bound as SQL
`NULL` and refused by the provider's `NOT NULL`, which names the table and the column; the library adds no check of its
own.

## Provider capability checks

Separate provider IDs with semicolons, such as `postgres;sqlite`. The build passes manifests from referenced
provider packages to the generator. The analyzer reports unsupported declarations and calls as
[`ORMLITE015` and `ORMLITE016`](generator-diagnostics.md#provider-capabilities).
See the [provider matrix](providers.md#capabilities-per-provider) for supported features.

## Provider registration

Set `OrmLiteRegisterProviders` to `false` to supply registration yourself. Call the provider factory’s
`Register()` before opening a connection.

For a runtime-only consumer, set `ExcludeAssets="analyzers"` on the package reference. The build assets and
actor setting remain available while the source generators are disabled.
