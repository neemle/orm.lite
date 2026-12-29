# Build, test, and package

[Documentation](README.md)

## Build, test, pack, demo

Plain dotnet commands, from a fresh clone, with the .NET 10 SDK or a later one:

```bash
dotnet build Neemle.OrmLite.slnx -c Release       # the library and its tests
dotnet test Neemle.OrmLite.slnx -c Release        # the tests; no database needed
dotnet pack Neemle.OrmLite.slnx -c Release -o artifacts -m:1   # the three packages
dotnet run --project demo                          # the demo on SQLite, a consumer of the packages in ./artifacts
```

## Test tiers

New tests go into exactly one tier. `tests/Unit/Neemle.OrmLite.Tests.Unit` reaches no database engine (SQLite included),
no process and no network, and reads no file other than committed repository files (docs, manifests, sources), read-only
and resolved from the checkout root (the one build output of another project it reads is the Integration assembly,
which the Unit project builds first, to check which fixtures that assembly holds): the generator runs over in-memory sources and the runtime against the ADO.NET
doubles of its `Doubles/` folder; `TierGuardTests` fails when the assembly references a driver. The tier runs from a
checkout only (`dotnet test` above). The Unit project compiles consumer code with Roslyn 4.8.0 on purpose (the minimum
compiler of the generator); the few tests that need a newer compiler sit in a second Unit-tier project, see "Test with a
newer compiler". The golden of the generated source
(`tests/Unit/Neemle.OrmLite.Tests.Unit/OrmLiteGolden/Expected`) is compared in this tier; after an intended generator
change rewrite it with `dotnet run scripts/GoldenCapture.cs`, review the diff and commit it with the change.
`tests/Integration/Neemle.OrmLite.Tests.Integration` runs the generated repositories of its `Model/` entities (the
generator runs as an analyzer, as in a consumer) against a fresh SQLite file and a fresh PostgreSQL database of the
server `ORMLITE_TEST_POSTGRES` names (the one class that creates trigram indexes needs the second server that
`ORMLITE_TEST_POSTGRES_EXT` names, and the class that runs the real `standard_conforming_strings` on/off case needs the
third server, a PostgreSQL 18, that `ORMLITE_TEST_POSTGRES_18` names, see "The steps of the CI test job").
Each tier is its own CI step with its own TRX and
skip gate (`tests/unit-allowlist.txt` and `tests/unit-witness.txt`, `tests/integration-*.txt`; the Integration tier runs
in three parts, see "The steps of the CI test job"; the Roslyn 4.14 harness and the ports project of the Unit tier have
their own steps and their own `tests/unit-roslyn14-*.txt` and `tests/unit-ports-*.txt`). Every Unit-tier step runs
before the CI job starts a server. `tests/Tests` is the older mixed suite; add nothing to it.

No test is in both tiers. `scripts/TierOverlap.cs` lists the fully qualified names of every test project of `tests/Unit`
and `tests/Integration` (`dotnet vstest <assembly> --ListFullyQualifiedTests`, so a display name hides nothing), removes
the namespace prefix of the test assembly, and fails when a class path and method is in both tiers, a tier holds no test,
or a project is missing or lists nothing. So a class that has a counterpart in the other tier carries the tier in its
name (`IntegrationMaterializedViewTests`). It reads the Release build:

```bash
dotnet build Neemle.OrmLite.slnx -c Release && dotnet run scripts/TierOverlap.cs -- check
```

```bash
dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit -c Release --collect "XPlat Code Coverage"
ORMLITE_TEST_POSTGRES='Host=127.0.0.1;Port=55433;Username=postgres' \
  dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration -c Release --collect "XPlat Code Coverage"
```

## Build and release versions

Project and package versions come from Git. The build configuration controls optimisation and does not select
a release version.

| Checkout | Version |
| --- | --- |
| `HEAD` is tagged `v1.2.3` | `1.2.3` |
| `HEAD` is tagged `v1.2.3-rc.1` | `1.2.3-rc.1` |
| Untagged `abc1234` with reachable tag `v1.2.3` | `1.2.3-dev.gabc1234` |
| Untagged `abc1234` before the first release | `0.1.0-dev.gabc1234` |
| Source archive without Git metadata | `0.1.0-dev.unknown` |

Use a full Git checkout to get the highest reachable version core. Release tags can have a leading `v`.
Use three numeric components below 65535, with an optional SemVer prerelease suffix. Leave out build metadata
(`+...`), since NuGet does not use it as part of package identity. If multiple tags on `HEAD` yield different
versions, the build fails. Assembly and file versions use the numeric core. Informational versions, package
versions, and exact package dependencies use the full resolved version.

### Pack for nuget.org

Only packages built from a SemVer tag may be published. Use this command to require a tag before packing:

```bash
dotnet pack Neemle.OrmLite.slnx -c Release -o artifacts -m:1 -p:OrmLiteRequireReleaseTag=true
```

CI verifies tag builds and keeps its packages in the local feed. When publishing, use only the three artifacts
matching the tag version.

## Run the demo on PostgreSQL

The demo needs no database server. To run it on PostgreSQL, start the throwaway one and override the provider block
(see the [demo guide](../demo/README.md#the-same-demo-on-postgresql)), the settings being the `OrmLite` section:

```bash
docker compose -f demo/compose.yaml up -d --wait   # a throwaway PostgreSQL on 127.0.0.1:55432
docker compose -f demo/compose.yaml down -v        # stop and remove it, and any volume it created, when done
```

The demo restores the packages from `./artifacts` into `artifacts/.demo-packages`; the demo's build notices that the
packed files changed and drops its restored copy of the three packages before restoring, so packing the same version
again and running the demo always uses the new build.

## Database coverage and test memory

The behavioural suites (queries, migrations, JSON documents, soft delete, trash and the refused restore) run on SQLite always
and on PostgreSQL when `ORMLITE_TEST_POSTGRES` holds the connection string of a server that may create databases (for
example `Host=127.0.0.1;Username=postgres`); each run creates and drops a database of its own.

The whole suite is memory-hungry: measured in a container, one test process running every test with
`xUnit.MaxParallelThreads=1` peaked at about 4.2 GiB on a quiet machine and at 4.98 GiB under a 5 GiB cap, and the
default parallel run was killed at 3 GiB and at 6 GiB. A run that ends with "Test host process crashed" and no failing
test has been seen under host load and may be the same kill (check `docker inspect --format '{{.State.OOMKilled}}'` and
exit code 137; it was not confirmed for those runs), so give the test container well over 5 GiB, pass
`-- xUnit.MaxParallelThreads=1` (`scripts/StepShape.cs` fails when a CI test step drops it), or run the suite in
`--filter` chunks. `--blame-crash` (CI passes it) records which test was running when the host died. The cause of the
size is not proven. The strongest suspect is that seven generator test helpers rebuilt about 150 metadata references and
a compilation on every call; they now share one list (`GeneratorReferences`). The consolidated run measures the peak
memory (`docker stats` of the test container, and the TRX) with that change; until then it is a suspect, not a finding.

## Run the CI test matrix

A plain local `dotnet test` stays green with the PostgreSQL classes skipped; only the skip gate turns a skip into a
failure. The CI test job runs twice, once per .NET runtime (`10.0.x` and `11.0.x`, each leg on its own runner and its
own throwaway server, `fail-fast: false`): the runtime can change what a test observes (the conversion of a `double` to
a `decimal` differs between them). The test project targets net10.0, so on the .NET 11 leg the test host rolls forward
to the installed .NET 11 runtime (`DOTNET_ROLL_FORWARD=LatestMajor`; the .NET 10 leg names the default `Minor`), and
`TestHostRuntimeTests` fails a leg whose host runs on another major than `ORMLITE_EXPECT_DOTNET` names. The shipped
libraries stay net10.0. The `aot-smoke` job publishes the NativeAOT consumer on both runtimes too (its target framework
follows the leg: `-p:AotSmokeTfm=net10.0` or `net11.0`) and compares the runtime the binary prints with the leg;
`scripts/MatrixShape.cs` fails when either job loses a leg or this wiring. Each leg uploads its own
`test-results-<version>` artifact. The CI test job starts the three services of `tests/compose.yaml` (the first
server, the `neemle/pg.lite:19` image, `postgres-ext`, the official `postgres:19-alpine` image, and
`postgres-18`, the official `postgres:18-alpine` image, see below) with `docker compose up --wait`,
logs the image id and digest each resolved to, sets `ORMLITE_TEST_POSTGRES` for the test step, runs `dotnet test`
with the TRX logger and one test thread (`xUnit.MaxParallelThreads=1`; the default parallel run was killed for
memory in a capped container),
and then runs `dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt
--require-postgres tests/skip-witness.txt`. The gate fails on a skipped test that is not on
`tests/skip-allowlist.txt` with a reason (the tests skipped on PostgreSQL by design), on a listed test that did not
skip, on a malformed or inconsistent TRX, and on a class of `tests/skip-witness.txt` (hand-written, server-only
classes) that is absent or has no passed result. `dotnet run scripts/WorkflowShape.cs -- check` fails when an edit
removes the compose step, the variable, the logger or the gate step from the test job, or loosens `tests/compose.yaml`
or `demo/compose.yaml` (the image tag, the exec-form health check, the loopback ports, the tmpfs); the test server starts
with `max_prepared_transactions=8` (a `command:` of `tests/compose.yaml`, because PREPARE TRANSACTION is disabled at the
default 0 and the prepared-transaction proof of the history-backed SoftDelete guard needs it) and
`scripts/ComposeCoherence.cs` fails the static stage when that setting is removed; both tools have a
`self-test` that CI runs first (in stage 1, before any test runs). The same run locally, against the throwaway server of
`tests/compose.yaml` (image `ORMLITE_TEST_PG_IMAGE`, default `neemle/pg.lite:19`; host port `ORMLITE_TEST_PG_PORT`,
default 55433; the file's header lists the other variables for the image's own port, role and data path; the demo's
own throwaway server is `demo/compose.yaml`, on the same image):

```bash
docker compose -f tests/compose.yaml up -d --wait
ORMLITE_TEST_POSTGRES='Host=127.0.0.1;Port=55433;Username=postgres' dotnet test tests/Tests -c Release \
  --logger "trx;LogFileName=tests.trx" --results-directory TestResults -- xUnit.MaxParallelThreads=1
dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt \
  --require-postgres tests/skip-witness.txt
docker compose -f tests/compose.yaml down
```

`tests/compose.yaml` starts a second throwaway server, the service `postgres-ext`, from the official
`postgres:19-alpine` image (the same major as `neemle/pg.lite`, the alpine variant; image variable
`ORMLITE_TEST_PG_EXT_IMAGE`, host port variable `ORMLITE_TEST_PG_EXT_PORT`, default 55434, loopback only). The
official image ships the contrib extensions that `neemle/pg.lite` does not, `pg_trgm` among them, so the one class
that creates a trigram index on a real server uses it, through the connection variable `ORMLITE_TEST_POSTGRES_EXT`;
every other test and the demo stay on `neemle/pg.lite`, except `PostgresStandardConformingStringsTests`, which
runs on the third server below (`postgres-18`). The Integration step that runs the Postgres-named classes
(part 2, below) sets that variable and no other step does, and the existing `docker compose up --wait` step starts
all three services, so CI gains no step; the `aot-smoke` job starts only the `postgres` service, by name.
`scripts/WorkflowShape.cs` judges the second service on its own (the alpine major-line tag, a `pg_isready` health
check over TCP, loopback ports, a tmpfs, no volumes and `POSTGRES_HOST_AUTH_METHOD: trust`, which the official image
needs to start without a password), requires the variable on those steps only, requires the
step that logs the image ids and digests (the log this paragraph points to) and requires the `aot-smoke` compose step to
name the service `postgres`;
`scripts/ComposeCoherence.cs` requires the same major as the first server for `postgres-ext`, four different host
ports and no other ports entry on a test server in any spelling (the demo's
55432, the first server's 55433, the one of `postgres-ext` and the one of `postgres-18`).
The tag is a moving major tag like the first server's:
the step after the compose step prints the image id and digest each image resolved to, before the first test runs (a
run whose compose step itself fails stops before it; `docker compose` then names the image it could not pull or start).

`tests/compose.yaml` starts a third throwaway server (ORML-441), the service `postgres-18` (`postgres:18-alpine`,
the official image, a moving major tag like the others); its image variable is `ORMLITE_TEST_PG_18_IMAGE`, its
host port variable `ORMLITE_TEST_PG_18_PORT`, default 55435, loopback only. PostgreSQL 19 refuses
`SET standard_conforming_strings TO off` (SQLSTATE 0A000) and a server below 19 accepts it, so the real on/off case of
the PostgreSQL literals needs a server of major 18; the stated minimum is 18, which stands for the range below 19.
PostgreSQL 16 and 17 are supported and are not run in CI. The connection variable is `ORMLITE_TEST_POSTGRES_18`; the
Integration step of part 2 sets it and no other step does. The existing `docker compose up --wait` step starts the
service, and the image-log step prints the image id and digest that `postgres-18` resolved to, so CI gains no step and
the `aot-smoke` job still starts `postgres` only. `scripts/WorkflowShape.cs` judges the service the way it judges
`postgres-ext` (the alpine major-line tag, a `pg_isready` health check over TCP, loopback ports, a tmpfs, no
volumes and the trust setting), requires its variable on the part-2 step only and requires the compose step of job
`test` to start every service of the file (it names none or all of them);
`scripts/ComposeCoherence.cs` requires its image major to
be 18 and different from the first server's, container port 5432 and a host port of its own. Run a class that uses it
locally with all three servers up:

```bash
docker compose -f tests/compose.yaml up -d --wait
ORMLITE_TEST_POSTGRES='Host=127.0.0.1;Port=55433;Username=postgres' \
ORMLITE_TEST_POSTGRES_18='Host=127.0.0.1;Port=55435;Username=postgres' \
  dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration -c Release \
  --filter "FullyQualifiedName~PostgresStandardConformingStrings"
docker compose -f tests/compose.yaml down
```

The class `PostgresTrigramIndexTests` of the Integration project runs on the `postgres-ext` server, the second one
(ORML-440). On a server that has
`pg_trgm` it creates the trigram index terms the library renders (plain, `lower()`, a JSON key, a collated term and an
index of two terms), reads the catalog for the access method and the `gin_trgm_ops` operator class, runs a `LIKE` read
that must use each index, and drops them through the derived revert; it also checks that the server refuses `DESC` and
`NULLS FIRST/LAST` on a trigram term in its own words. Its first step lists `pg_trgm` among the extensions the server
offers, so a variable pointed at the wrong image fails there. `Trigram_without_extension_on_postgres` of
`PostgresJsonKeyIndexTests` stays on `neemle/pg.lite` and proves the refusal when the extension is missing. Not claimed:
locale-dependent or non-ASCII trigram extraction, any collation but `C`, and speed. Run it locally against both servers
that `docker compose up` starts (a run without the second variable skips the class and stays green):

```bash
docker compose -f tests/compose.yaml up -d --wait
ORMLITE_TEST_POSTGRES='Host=127.0.0.1;Port=55433;Username=postgres' \
ORMLITE_TEST_POSTGRES_EXT='Host=127.0.0.1;Port=55434;Username=postgres' \
  dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration -c Release \
  --filter "FullyQualifiedName~PostgresTrigramIndexTests"
docker compose -f tests/compose.yaml down
```

## The steps of the CI test job

The job `2 test` is a cascade, not one long step. A failing step stops the ones after it (the upload of the TRX files
and the crash and hang dumps still runs), and each step has a name that says what it runs, a timeout of its own below
the 60 minutes of the job, and its own TRX in `TestResults`. In order: build (15 minutes), pack (10), the three
projects of the Unit tier, which run before any server starts (the ports project, the Unit project and the Roslyn 4.14
harness, each 10 minutes and then its gate), the non-UTC re-run of the Unit tier (10, then its gate), the PostgreSQL
servers of `tests/compose.yaml`, the older mixed
suite `tests/Tests` with `tests/skip-allowlist.txt` and `tests/skip-witness.txt` (15, then its gate), its non-UTC
re-run (10, then its gate), the
Integration tier in three parts, each with a timeout of 25 minutes and a gate of its own, and the non-UTC re-run of the
Integration tier (10, then its gate).
`scripts/StageShape.cs` fails when a step or a gate of a Unit-tier row comes after the compose step:

| Part | Filter of `dotnet test` | TRX and gate lists |
| --- | --- | --- |
| 1 consumer builds | `FullyQualifiedName~.ConsumerBuild.` | `integration-consumer.trx`, `tests/integration-consumer-allowlist.txt`, `tests/integration-consumer-witness.txt` |
| 2 Postgres-named tests | `FullyQualifiedName!~.ConsumerBuild.&FullyQualifiedName~Postgres` | `integration-postgres.trx`, `tests/integration-postgres-*.txt` |
| 3 every other test (SQLite and engine-neutral) | `FullyQualifiedName!~.ConsumerBuild.&FullyQualifiedName!~Postgres` | `integration-rest.trx`, `tests/integration-rest-*.txt` |

The step of part 2 also sets `ORMLITE_TEST_POSTGRES_EXT` (the second server, above) and `ORMLITE_TEST_POSTGRES_18` (the
third); parts 1 and 3 set neither, and `scripts/WorkflowShape.cs` fails a step that runs the Postgres part without
either and a step that sets either elsewhere.

The three filters are a complete partition of the Integration project (a test matches exactly one), so every test runs
once and a new test needs no list change to run; `scripts/WorkflowShape.cs` fails a filter set that leaves a hole or
overlaps and a step that is removed; the non-UTC re-run of the Integration tier (a step with `TZ` that writes
`integration-zone.trx`) runs some tests a second time and stands outside the partition (with `scripts/StepShape.cs` for the timeouts and the TRX names and
`scripts/StageShape.cs` for the order of the steps). Part 2 and part 3 split by the word Postgres in the full name of the test
(namespace, class and method), so a class with a method named `Postgres_...` and others (`IntegrationMaterializedViewTests`,
`RoundTwoRefusalOrderTests`, `TableReadTypeTests`) has its tests in both and is a witness of both lists. A skipped test
by design goes into the allow-list of the part it runs in (the old single list `tests/integration-allowlist.txt` that
some test comments still name is these three lists). Each tier collects coverage in one `dotnet-coverage` session in
server mode, with cobertura output: a step starts the session (`collect --server-mode --background --session-id <tier>
--settings tests/<tier>-coverage.xml`), every test step of the tier runs through `dotnet-coverage connect <tier>`, and
`dotnet-coverage shutdown <tier>` writes `TestResults/<tier>.cobertura.xml`; nothing is merged. The Unit session ends
before any server starts, the non-UTC re-runs are outside coverage, and both settings files list exactly the five
product assemblies. After each shutdown `scripts/CoverageGate.cs` runs in `--mode report`: it prints the per-assembly
figures, does not fail on a figure below 100 percent, and refuses an assembly set other than the five and an assembly
with zero branches (`scripts/StepShape.cs` pins the session, the connect of each step, the shutdown and the report, and
refuses a merge). Four facts about the cascade that are easy to miss:
the step timeouts add up to more than the 60 minutes of the job (they are ceilings, each far above what the step
needs; the job timeout is the real bound and a killed job ends before the later steps, the coverage shutdown being among the
last, so a job killed by its timeout has no Integration coverage file); a step that runs tests, a gate or coverage may not
hide its exit code (`|| true`, a pipe, `set +e`, `shell:`; `scripts/WorkflowShape.cs` refuses it) and may not drop the mini
dump types of the crash and hang blame (`scripts/StepShape.cs`); the upload keeps the whole `TestResults` folder (the
TRX files, the cobertura files and the dumps; `scripts/MatrixShape.cs` pins `path: TestResults`); and the witness lists
of the tier name the classes that must have run, not every class (about 44 test classes of the Integration project are
in no witness list, which this split did not change: the partition runs every test, the witness list only proves that
the named classes passed). The same run of one part locally:

```bash
ORMLITE_TEST_POSTGRES='Host=127.0.0.1;Port=55433;Username=postgres' \
  dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration -c Release \
  --filter "FullyQualifiedName!~.ConsumerBuild.&FullyQualifiedName~Postgres"
```

A new test project, or a new part of one, needs a row in `GateTable()` of `scripts/StageShape.cs` (the one table of
the test job: Id, Job, Project, TRX, allow-list and witness list), its test step and its gate step in `ci.yml`, and
its two list files `tests/<name>-allowlist.txt` and `tests/<name>-witness.txt`, each under `merge=union` in
`.gitattributes` (`scripts/AppendOnlyLists.cs` checks that). One rule set holds for every row: exactly one step
writes the row's TRX, runs its project and has no `shell:` and no `if:` but `success()`; exactly one step is the
gate `dotnet run scripts/SkipGate.cs -- check TestResults/<trx> <allow-list> --require-postgres <witness>` as a
whole command (no extra argument, another list or a missing witness), after its test step and before the next row's;
every `dotnet test` step and every skip-gate command of `ci.yml` belongs to a row; and `StageShape.cs -- check` also
reads the disk, so a test project (the tier folders and the legacy set of `build/TestTierGuard.targets`) or a
top-level `tests/*-allowlist.txt` or `*-witness.txt` that no row names fails, and so does a row whose file is
missing. Each message names the row. What it cannot see: deleting the row, both steps and the test project together,
which is a test deletion that review owns (`scripts/WorkflowShape.cs` and `scripts/StepShape.cs` keep their own pins
and read nothing from the table).

## Run the non-UTC tests

The test job runs the data-literal tests once more under a non-UTC time zone (`TZ=Pacific/Auckland`) in three steps,
each with its own TRX and gate and none under coverage:

| Suite | Filter of `dotnet test` | TRX and gate lists |
| --- | --- | --- |
| Unit tier, before any server starts | `FullyQualifiedName~DataLiteral\|FullyQualifiedName~LocalZoneInForce` | `unit-zone.trx`, `tests/unit-zone-*.txt` |
| `tests/Tests` | `FullyQualifiedName~DataLiteral&FullyQualifiedName!~Postgres` | `zone.trx`, `tests/zone-*.txt` |
| Integration tier | `FullyQualifiedName~DataLiteral\|FullyQualifiedName~LocalZoneInForce` | `integration-zone.trx`, `tests/integration-zone-*.txt` |

Each allow-list is empty (nothing may skip) and each witness list names the classes that must pass. Each tier has a
tier-named `LocalZoneInForce` test, and the Integration one asks the SQLite engine for the same conversion. A
`DateTimeKind.Local` moment is converted to UTC when it is written as a literal or bound, and the default UTC runner
cannot tell that conversion from none; `scripts/StepShape.cs` fails when a step or its gate goes.
The same run locally (needs the zone database; without it the zone falls back to UTC and the `LocalZoneInForce` tests
fail):

```bash
TZ=Pacific/Auckland dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit -c Release \
  --filter "FullyQualifiedName~DataLiteral|FullyQualifiedName~LocalZoneInForce"
TZ=Pacific/Auckland dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration -c Release \
  --filter "FullyQualifiedName~DataLiteral|FullyQualifiedName~LocalZoneInForce"
TZ=Pacific/Auckland dotnet test tests/Tests -c Release \
  --filter "FullyQualifiedName~DataLiteral&FullyQualifiedName!~Postgres"
```

## Test the provider ports

The core is also run on a third provider that is not PostgreSQL and not SQLite.
`tests/Unit/Neemle.OrmLite.Tests.Unit.Ports`, a second project of the Unit tier,
references the Runtime and Sql projects only (no provider package, no driver) and holds a fake provider built from the
public ports: a serializer, a capability set and an actor stamp (it supplies no migration planner, so the core's
lock-free default runs), over an ADO.NET source that returns canned rows. Its tests run the migration runner and a
query on it. Its `ReferenceSetTests` fail when the assembly references, or its runtime set holds, a shipped provider
or a driver, and it takes the same banned-API analyzer over `tests/engine-apis.txt` as the Unit project, which its
`BannedApiWiringTests` read back from the build. The test job runs the project in a step of
its own with its own TRX (`TestResults/unit-ports.trx`, a TRX logger overwrites a file of the same name, so each test
project has its own step), and gates it with `tests/unit-ports-allowlist.txt` (empty) and
`tests/unit-ports-witness.txt`. The
neutrality ratchet, `CoreNeutralityTests` of the main test project, scans the Runtime and Sql sources for provider
types, ids and SQL text and fails on any that `tests/Tests/Ports/core-coupling-allowlist.txt` does not
record; that list is empty and a line is never added to it. The same test freezes the project references. The
same run locally:

```bash
dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Ports -c Release
```

## Test with a newer compiler

A few tests compile consumer code and need a compiler newer than the one the Unit project pins. The Unit project
references `Microsoft.CodeAnalysis.CSharp` 4.8.0 on purpose, the minimum compiler of the generator, and that compiler
ignores `[OverloadResolutionPriority]`, which the compiler honours from C# 13. `tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14`
is a second project of the Unit tier on Roslyn 4.14.0 for those tests (the two-null binding of the `CreateIndex` and
`CreateUniqueIndex` calls that the unfiltered overloads keep at C# 13, the binding of a key next to a filter at C# 13, and
the same two-null shapes at C# 12 asserted to be CS0121); it is a sibling folder of the Unit project because
`scripts/TierRootGuard.cs` allows test projects under `tests/Unit` and `tests/Integration` only, apart from the closed
legacy set `tests/Tests`, which only shrinks. It is a Unit-tier project in every other respect: it
references the Runtime project and no provider or driver (its own `TierGuardTests` fails on `Npgsql`,
`Microsoft.Data.Sqlite` and `SQLitePCLRaw.core` among its references, and on a driver or any product assembly but Runtime
in the runtime set that its consumer compiles are handed, which a project reference to a provider would put there),
grants no `InternalsVisibleTo` (it sees the public API only), is unsigned, and runs the banned-API analyzer over
`tests/engine-apis.txt` (the target that copies the list, `build/EngineApisBannedSymbols.targets`, is imported by both
projects; its `BannedApiWiringTests` fail when the copy is not there or is not among the additional files that the compiler
received, which the target records after the compile, and that analyzers were not switched off (`RunAnalyzers=false`, committed or
on the command line) and the banned-API analyzer is among the ones the compiler got; a `NoWarn`, pragma or severity
line naming the two ban rules is refused by the Unit test `EngineApisListTests`; a repository-wide or category-wide
severity switch in an editorconfig or globalconfig that names neither rule, and anything only a build of a planted
violation would show, is not caught). The test job runs it in a step of its own
after the Unit tier, with its own TRX (`TestResults/unit-roslyn14.trx`), no PostgreSQL variable and no `--filter`, and
gates it with `tests/unit-roslyn14-allowlist.txt` (comments only: nothing may skip) and `tests/unit-roslyn14-witness.txt`
(the classes that must pass, written by hand; its own `WitnessListTests` fails when the list and the test classes of the
assembly differ). `scripts/StageShape.cs` pins the two steps and their order, `scripts/StepShape.cs` pins the step (the
TRX, no filter, no variable, no `if:`, its place after the Unit gate, the blame flags) and its gate, and
`scripts/WorkflowShape.cs` refuses an `if:` on either and the variable on the step. The harness runs in the coverage
session of the Unit tier (the coverage gate measures the five product assemblies), and `scripts/DependencyAudit.cs` audits
its packages with the rest of the solution. The same run locally:

```bash
dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14 -c Release
```

A test joins the harness only if it needs a compiler newer than the Unit project's; everything else is a Unit test, so
the minimum compiler keeps covering the generator. The exception is the tests that guard the harness itself (the
reference and runtime-set guard, the witness-list tie, the banned-API wiring), which compile nothing. Retirement: when the
Unit project's Roslyn pin moves to 4.12 or later, merge the compile classes of the harness into the Unit project and
delete the harness, its line in `Neemle.OrmLite.slnx`, its guard tests, its step, its two lists, their `.gitattributes`
entries and the guard pins in one change (the shared banned-API target stays, the Unit project imports it).

## Verify the packages

CI (`.github/workflows/ci.yml`) then runs `dotnet run scripts/PackCheck.cs -- package artifacts`
(the entries, versions and dependencies of the three packages (the rules for the Composer and JsonLite dependencies are one function with a self-test that PackCheck runs first) and the throwaway-consumer matrix, which includes consumers of a `[JsonColumn]` with no JSON build property and with the roots a consumer lists: default reference,
runtime-only, analyzer-only, default tenant, downstream project, central package management,
`PrivateAssets=all`, a lock file, and consumers of only the Sqlite
package, only the Postgres package, both and neither, which also prove the registration, the default provider list,
the opt-out and an application over a data library), `-- demo-guard` (the demo must reference the packages at the packed
version, never a project or an assembly, and carry no `nuget.config` or `global.json` of its own) and
`-- demo-guard-self-test` (the guard's own bypass cases). Every consumer restores Neemle.CSharpComposer and Neemle.JsonLite, and the
provider consumers Npgsql and Microsoft.Data.Sqlite, from the package cache (`ORMLITE_PACK_PACKAGES`,
`NUGET_PACKAGES` or the user cache), so restore the solution first. CI also packs again in two demo jobs and runs the
demo on SQLite (no service) and against a PostgreSQL started from `demo/compose.yaml` with `docker compose up --wait`,
requiring the `demo ok` line from each, the soft delete and refused restore chapter included (see demo/README.md).
CI packs into the workspace only; nothing is published.

The package check also compares the packed `buildTransitive/Neemle.OrmLite.targets` and `.props` with
`src/Core/assets` byte for byte. The pack takes those two files only from `src/Core/Core.csproj` (the two `None` items
of the `OrmLitePackContent` target); a copy of the assets anywhere else in the repository is not compared.

## CI stages

The CI jobs run in four ordered stages, each a set of jobs that `needs` the one before: `1 static` (every guard and
self-test that needs no server, then `dotnet build -c Release -warnaserror`, then the dependency audit below), `2 test`
(one leg per .NET runtime),
`3 package` and `3 aot-smoke` (the packages with the consumer matrix, and the NativeAOT smoke on both runtimes), and
`4 demo-sqlite` and `4 demo-postgres`. A stage starts only when the one before it passed, so a broken gate or build
stops the run early, and the jobs of one stage run in parallel; the test legs build again rather than take the build
of stage 1 (one extra build in the run, and no artifact hand-off). `scripts/StageShape.cs` fails when a job loses its
stage name, its `needs` or a gate step of its stage, when a job-level `if:` or a `continue-on-error` could skip a stage,
or when an uploaded artifact has no `retention-days`; the test results are kept for 7 days.

CI runs on Linux only: Windows and macOS are untested, and the SQLite file-shard path already refuses them
([Sharding](sharding.md)). `1 static`, `3 package` and `4 demo-sqlite` run on the shared self-hosted runners
(`hel1-small`), which have no Docker; for a pull request from a fork those three run on `ubuntu-latest`. Every other
job runs on `ubuntu-latest`.

## Dependency audit

`Directory.Build.props` keeps `NU1901`-`NU1904` (the NuGet audit warnings) in `WarningsNotAsErrors` on purpose: a local or
offline build must not go red on an advisory, and `dotnet build -warnaserror` therefore never fails on a vulnerable
package. The gate is `scripts/DependencyAudit.cs`, run in the `1 static` job of `.github/workflows/ci.yml`: its
`self-test` before the build, its `check` after the strict Release build (it needs the restore of that build).
`scripts/StageShape.cs` pins both steps, their order and their exit codes, so deleting or masking one fails the stage guard.
The check reads every project of `Neemle.OrmLite.slnx`, so the Roslyn 4.14 harness (see "Test with a newer compiler")
and its `Microsoft.CodeAnalysis.CSharp` 4.14.0 are audited without a line of their own.

```bash
dotnet restore Neemle.OrmLite.slnx
dotnet run scripts/DependencyAudit.cs -- check              # the solution; `check path/to/X.csproj` audits one project
dotnet run scripts/DependencyAudit.cs -- self-test          # no network
```

- **What fails.** A package of High or Critical severity, direct or transitive, in any project of `Neemle.OrmLite.slnx`
  (the message names the project, framework, package, resolved version, severity and advisory URL). Moderate and Low are
  printed as `WARN` and do not fail. Two readings are unioned: `dotnet list <slnx> package --vulnerable
  --include-transitive --format json --no-restore` (it exits 0 on a finding, so the script parses the JSON) and the
  `NU1903` / `NU1904` entries that the restore logged in each `obj/project.assets.json`. The second exists because, on the
  SDK 10.0.100, `dotnet list package --vulnerable` did not report log4net 2.0.8 (critical) although the restore of the same
  project logged `NU1904` for it (the SDK 11.0.100 reports it). The assets file is read in version 3 (SDK 10.0.100) and
  version 4 (SDK 11.0.100, which runs this job: `setup-dotnet` installs `10.0.x` and `11.0.x`, the repository has no
  `global.json`, so the newest SDK present runs it, and a newer SDK on the `ubuntu-latest` image of a fork run may
  change that); any other version fails the step with "not an assets file of a verified version" until a real restore of
  that SDK is captured as a fixture and the version is added to `AssetsVersions` in the script.
- **Fails closed.** It also fails when the audit could not be read: empty or non-JSON output, an unknown JSON `version`
  (the script reads version 1), a non-empty `problems` list, no source, a solution project missing from the output, a
  non-zero exit of `dotnet list`, a project with no `obj/project.assets.json`, or a restore that logged `NU1900` (audit
  source unreachable; this one is not retried, it says `no audit data`: rerun the job). A clean run lists each project with its path only, so a project without `frameworks` is clean; it is
  the checks above that tell a clean run from one that read nothing.
- **Outage.** The vulnerability source (nuget.org) is now a dependency of the stage that gates every other stage. An
  unreachable source is retried 3 times (5 s, then 15 s apart) and then fails, and a `dotnet list` that hangs is cut after
  2 minutes per attempt; a finding is never retried. A red step that
  says `no audit data` is a rerun of the job, not a code change.
- **Exempt list.** Only the files in the closed list in `scripts/DependencyAudit.cs` may set `NuGetAudit=false`, each with
  its reason: the four NativeAOT smoke projects (`tests/AotSmoke`, `ForeignKeysAot`, `SchemaDiffAot`, `StreamingAot`) are not
  in the solution (their publish needs the linux-x64 ILCompiler packs), are CI-only consumers that are never shipped, and take
  no package of their own beyond project references to `src/` and `Neemle.CSharpComposer` or `Neemle.JsonLite`, which the
  solution audits; `tests/PackConsumer/Consumer.csproj.template`, `scripts/PackCheck.cs` and the integration tier's
  `ConsumerBuild.cs` are the text of throwaway consumer projects written at run time. The check scans `*.csproj`, `*.props`,
  `*.targets`, `*.template`, `*.rsp`, `*.cs`, `*.yml` and `*.yaml` (outside `bin`, `obj`, `artifacts`, `.git`, `node_modules`,
  `TestResults` and `.tools`, at any depth) for `NuGetAudit=false` or `NuGetAuditMode=direct` as an XML element, a `-p:`
  switch or a `NuGetAudit: false` / `NuGetAudit=false` assignment, with or without single or double quotes (a line that
  starts with `//` or `#` is a comment and is not read; a value computed from another property is not seen), so a setting in a shared props or targets file, or in a generated consumer,
  is seen too. It fails for an unlisted file that sets it and for a listed file that no longer does.
- **Not covered.** `demo/`, `examples/` and `artifacts/` (committed evidence) are outside the solution, are not shipped
  and set no `NuGetAudit=false`; the ILCompiler and runtime packs that a NativeAOT publish downloads are covered by no
  gate here (a residual risk). `dotnet list package --vulnerable` ignores `NuGetAuditSuppress`, `NuGetAuditLevel`, a
  `NoWarn` of `NU1903` / `NU1904` and `NuGetAudit=false` (checked on the SDK 10.0.100: it still reported Newtonsoft.Json
  12.0.1), while the restore honours them; so they narrow the restore-log channel only, and the scan above polices just
  `NuGetAudit=false` and `NuGetAuditMode=direct`. This item builds no suppression.
- **Policy (provisional, owner decision open).** A newly published High or Critical advisory fails the stage on every pull
  request, push and tag with no code change, until the package is bumped. That includes a release: `release.yml` needs a
  green CI run for the tag, and a tag push runs `1 static` again with fresh advisory data. This is the default of the tech
  lead, not yet the owner's answer (OQ-1: the alternative is a scheduled or release-prep job, the same script with the
  step moved); a per-package suppression with an expiry (OQ-2) does not exist.
- **When main goes red on an advisory.** Read the `FAIL: vulnerable package:` line, bump or replace the package (the
  version is in the project file, or in `Directory.Build.props` for the two library versions), and push; unrelated pull
  requests stay red until that lands. Do not set `NuGetAudit=false` to make it pass: the check refuses it, unless the
  exempt list in `scripts/DependencyAudit.cs` is widened in the same change, which a reviewer sees.
- **Fixtures.** `scripts/fixtures/dependency-audit/` holds captures of real runs (SDK 10.0.100, vulnerability data of
  2026-12-06), not files written from the parser's assumptions: the `dotnet list` JSON of this solution and of scratch
  projects outside the repository, a refused source, an unreachable one, and the `project.assets.json` of a clean and of a
  log4net 2.0.8 project, and the `dotnet list` of that log4net project, which reports nothing (`list-blind-sdk10.json`), from
  the SDK 10.0.100, and the same kinds of capture from the SDK 11.0.100 (`*-sdk11.json`,
  taken in the `mcr.microsoft.com/dotnet/sdk:11.0` image, byte for byte). In the SDK 10 captures only the checkout path is
  replaced (`/work/repo`, `/work/scratch`, `/home/user`). Refresh them by
  re-running the same command on projects that restore the same packages.

## Landing replays: the append-only lists

Branches append to the same few files, so a landing replay (merging or rebasing a branch over a newer `main`) used to
stop on a conflict that was always resolved the same way, by hand. `.gitattributes` now marks the 16 skip-gate lists
(every `tests/*-witness.txt` and `tests/*-allowlist.txt`) `merge=union`: git keeps both sides of a conflicting hunk, one
after the other, so a replay of two appends goes through with no conflict and nothing to edit. The other files still
conflict, and are resolved like this:

- `CHANGELOG.md`: keep both sides, `main`'s bullets first, each bullet whole (its indented continuation lines with it) and
  each `###` heading once. It stays out of union because a bullet is edited in place and spans lines: on the experiment
  of ORML-431 union dropped a continuation line that both sides shared, and kept both versions of a reworded bullet,
  with no gate to see either.
- `tests/Tests/Corpus/INDEX.md`: never merge it; take either side and regenerate it with `dotnet run scripts/CorpusCapture.cs -- capture`.
- `tests/Tests/Ports/core-coupling-allowlist.txt`: a ratchet. An entry is lowered or deleted, never added, so keep the
  lower count of each entry and delete an entry one side deleted.
- `tests/engine-apis.txt`: keep both sides inside the category block they were added to; a line both sides edited is
  one line, the edited one.

Union is for appends only. A branch that removes or rewrites an entry (a skip that is lifted, a witness class that
moves) is not an append: when the other branch touched the neighbouring lines, union brings the removed lines back.
After the replay of such a branch, look at the lists it removed from and delete the entry again; the stage 2 skip gate
fails with `stale allow-list entry` if the line stays. `scripts/AppendOnlyLists.cs` runs in the `1 static` job (a
self-test of its rules, then a check) and fails on the damage union can leave without a marker: an entry key twice in
one list (both branches added the same class or test), a `#` comment block with no entry directly below it (the header
at the top of a file excepted), a list without its final newline or with a carriage return, a list in `tests/` that
`.gitattributes` leaves out of union, and a file under union that is not such a list. Run it locally with
`dotnet run scripts/AppendOnlyLists.cs -- check` after a replay.

Known limits of this setup:

- The union attribute is honoured by a local `git merge` or `git rebase`, which is what a landing replay runs. It is not
  relied on for GitHub's server-side merge or the "Update branch" button (not verified there); a conflict raised there is
  resolved by hand as described above.
- A free-standing `#` note in a list (a trailing note, or a comment above a blank line) is refused by the guard although
  `scripts/SkipGate.cs` would accept it. That is by design: union would separate such a comment from its entry.
- `scripts/StageShape.cs` pins a step command by its prefix, so a `|| true` tail on the pinned `AppendOnlyLists.cs` step
  still passes the pin (the same holds for every other pinned gate).
- The union set is derived from the file-name suffix (`-witness.txt`, `-allowlist.txt`). A list that is renamed out of
  that pattern conflicts on a replay instead of merging, which fails safe.

## Workflow retention

`.github/workflows/retention.yml` cleans the history of workflow runs by itself, with no switch to turn on and no step
for a person. It runs after every finished `ci` run (on any branch or pull request), once a day as a backstop, and on
request, and on each of them it deletes: it keeps the newest 20 workflow runs of the repository, counted over all
workflows together (the `keep` input of a manual run, never fewer than 5), and deletes every older completed run that was
created at least 7 days ago, which deletes its logs and artifacts. No run younger than 7 days is deleted. The runs of the
retention workflow itself, one for each finished `ci` run, are left out of that count so that they cannot push a `ci`
run out of the 20, and are trimmed on their own to the newest 5 under the same 7 day floor. It never
deletes the run it is executing in nor a run that is queued, in progress or waiting, and a run that is already gone
counts as deleted. The only workflow that uploads artifacts is `ci` (the test results, kept for 7 days), so deleting
the runs leaves no artifact behind. A manual run has a `dry_run` input, false by default, to only list what would be
deleted. GitHub starts a workflow that listens to another workflow only from the default branch, so the automatic runs
start once the file is on `main`. Its token has `actions: write` and `contents: read` only, overlapping runs queue one
after the other, and `scripts/RunRetention.cs` calls the GitHub API for the list of runs and for the deletion of one
run, nothing else, so no branch, tag, release or file is touched. `scripts/RunRetention.cs -- self-test` checks the
selection (fewer runs than the limit, exactly the limit, more, unsorted input, the current run, runs that are not
completed, a limit below 5, ties in the creation time, the one count over all workflows, and the retention runs left
out of it and trimmed to 5) and the dry-run setting, and `scripts/RetentionShape.cs` pins the workflow: its three
triggers, the `false` default of `dry_run`, that nothing gates the deletion, and the count that leaves the retention
runs out; both run in stage 1.

## Packed README checks

`dotnet run scripts/PackCheck.cs -- package artifacts` also runs `dotnet run scripts/ReadmeCheck.cs -- all artifacts`:
each of the three packages must carry `src/PackageReadme/README.md` as its `README.md`, that file must have the
Status, Install, Quickstart, Providers and Documentation sections, name the three packages, link only to public URLs
of this repository, give no local-feed step (`dotnet pack`, `nuget add source`) and no line over 120 characters, and
every file that git tracks, this script included, must be free of references to documentation that is held outside
the repository (the patterns are assembled at the top of the script, so that the script does not spell them). Every
tracked file is scanned whatever its name, except a binary one (a NUL byte in its first 8000 bytes); an ignored or
untracked file is never scanned, so an agent's local files cannot turn the check red. The same run refuses a
`src/Packaging.props` that does not pack exactly the consumer README (item, `PackagePath`, `Pack`, `PackageReadmeFile`),
a `scripts/PackCheck.cs` that does not call its guard function with `all` and test the exit code, and a
`.github/workflows/ci.yml` whose `package` job does not run `ReadmeCheck.cs -- self-test`, `ReadmeCheck.cs -- source`
and `PackCheck.cs -- package` in that order. `ReadmeCheck.cs -- self-test` feeds each rule a violating and a clean
input, the tree rules each in a throwaway git repository started without the caller's `GIT_*` variables and git
configuration; CI runs it first, then `-- source` as a step of its own, which catches a removed call in
`PackCheck.cs`, then `PackCheck.cs -- package artifacts`.

## Signing key

The first-party assemblies are signed with one public key so that an `InternalsVisibleTo` grant names an assembly by
name and key, and an assembly of a consumer that is only named like a friend sees no internal member
(`build/Signing.props`, ORML-378). Nothing in the build holds a secret: `PublicSign` is on, so the compiler stamps the
public key and signs nothing.

What is recorded here is what can be checked.

- The key is `build/OrmLite.public.snk`, a strong-name public key file of 288 bytes: a 12-byte header (RSA sign
  `0x2400`, SHA-1 `0x8004`, the 276 bytes that follow), then a CryptoAPI public key blob (type `0x06`, version 2, key
  algorithm `0x2400`, the magic `RSA1`, 2048 bits, public exponent 65537, a 256-byte modulus). The same bytes, as hex,
  are `OrmLitePublicKey` in `build/Signing.props`, which the `InternalsVisibleTo` grants of `src/Runtime`, `src/Sql`,
  `src/Sqlite` and `src/Postgres` carry.
- Its public key token is `0f85fe9110cb8a27` (the last eight bytes of the SHA-1 of the file, reversed), which the built
  Runtime, Sql, Sqlite, Postgres and Generator assemblies carry.
- It was added by commit `9de88cd4` (ORML-378, 2026-12-01). No release contains it: the tag `v0.1.0` is older.
- A test keeps it public-only. `tests/Tests/Signing/PublicKeyBlobTests.cs` reads every `*.snk` under the repository
  (whatever the case of the extension, not in `bin`, `obj` or `.git`) and fails unless the one it finds is
  `build/OrmLite.public.snk` and has exactly that layout, so a key pair (`sn -k` writes a private key blob with the
  magic `RSA2`, 596 bytes for 1024 bits and 1172 for 2048) or a second `.snk` file cannot be committed unnoticed. It also
  fails unless `build/OrmLite.public.snk` equals `OrmLitePublicKey` and the public key of the built Runtime assembly,
  and unless the token given above is the token of the file. The layout in that test is written from the
  strong-name format, not read from the file.

What is **not evidenced**: who generated the key pair, how, when and where, and whether a private half exists anywhere.
Neither the repository nor its history says. The file holds the public half only, which is what the test proves; that
no private half exists is not a claim this repository can make.

To replace the key, which is the owner's decision (it changes the public key token and with it every grant at once, and
after a release it breaks every friend that names the old key), generate the pair in memory and write the public half
only, then put the same bytes, as hex, into `OrmLitePublicKey`:

```csharp
using System.Security.Cryptography;

using var rsa = RSA.Create(2048);
var modulus = rsa.ExportParameters(includePrivateParameters: false).Modulus!;
var file = new byte[288];
new byte[] { 0x00, 0x24, 0x00, 0x00, 0x04, 0x80, 0x00, 0x00, 0x14, 0x01, 0x00, 0x00 }.CopyTo(file, 0);
new byte[] { 0x06, 0x02, 0x00, 0x00, 0x00, 0x24, 0x00, 0x00 }.CopyTo(file, 12);
"RSA1"u8.CopyTo(file.AsSpan(20));
BitConverter.GetBytes(2048).CopyTo(file, 24);
BitConverter.GetBytes(65537).CopyTo(file, 28);
Array.Reverse(modulus);                            // the blob keeps the modulus little-endian
modulus.CopyTo(file, 32);
File.WriteAllBytes("OrmLite.public.snk", file);
Console.WriteLine(Convert.ToHexString(file));      // the new OrmLitePublicKey
```

The private parameters never leave the process, so nothing but the public file exists afterwards.

## Repository layout

- `src/Generator`: the net10.0 analyzer (entity and migration generators and the capability analyzer; they render through Neemle.CSharpComposer)
- `src/Runtime`: the runtime assembly (attributes, migrations, query layer, history, soft delete)
- `src/Sql`: the standard SQL grammar kit the providers share
- `src/Postgres`, `src/Sqlite`: the providers; each packs its assembly, its capability
  manifest and the props file that declares it to the build
- `src/Core`: the core packer: analyzer in `analyzers/dotnet/cs`, runtime and Sql kit in `lib/net10.0`, build
  assets in `buildTransitive`
- `src/Packaging.props`: the metadata the three packages share
- `src/Directory.Build.props`, `tests/Directory.Build.props`: a project is named by its folder, so `src/Postgres` builds
  the assembly, root namespace and package id `Neemle.OrmLite.Postgres`; the prefix is written once, as `OrmLiteRoot` in
  the root `Directory.Build.props`. A file's namespace is the root namespace plus its folder path, and the build fails
  (IDE0130 as an error, set in the `.editorconfig` files under `src/` and `tests/`) when one is not. The exceptions are
  folders with their own `.editorconfig` that gives the reason: the public diagnostics types of
  `src/Runtime/Diagnostics` stay in `Neemle.OrmLite`, and `tests/Tests/Corpus/Support` keeps
  `Neemle.OrmLite.Tests.Corpus` because a golden embeds it
- `build/Signing.props`, `build/OrmLite.public.snk`: the strong name of the first-party assemblies, see
  [Signing key](#signing-key)
- `src/PackageAssets`: the SVG logo and icon originals, plus the 128 x 128 `icon.png` used by all three packages;
  [the asset guide](../src/PackageAssets/README.md) covers the light and dark variants and how to regenerate the PNG
- `CHANGELOG.md`: what changed in each version of the packages
- `src/PackageReadme/README.md`: the short consumer README that is packed into all three packages, in place of this
  file; it links only to public URLs of this repository
- `tests/Tests`: the library's own tests (the generator driven over fixtures, the query layer over an
  in-process SQLite; the PostgreSQL half needs a server, see "Build, test, pack, demo")
- `tests/compose.yaml`, `tests/skip-allowlist.txt`, `tests/skip-witness.txt`: the throwaway PostgreSQL that is the local
  twin of the CI test job's service, and the two lists the skip gate reads
- `tests/PackConsumer`: the throwaway consumers that `scripts/PackCheck.cs` builds from the packed package
- `scripts/`: thirteen file-based C# tools (`dotnet run scripts/X.cs`), no shell: `PackCheck.cs` (package entries, the
  consumer matrix, the demo guard), `ReadmeCheck.cs` (the packed README is the consumer README, and no file names
  documentation outside this repository), `PackVersions.cs` (every packed assembly carries the package version),
  `NupkgTool.cs` (lists or shows a package's entries), `CorpusCapture.cs` (the rendered-text corpus), `SkipGate.cs`
  (fails the test job on a skipped test that is not allow-listed), `WorkflowShape.cs` (fails when the workflow drops
  the compose step, the variable or the gate), `StepShape.cs` (fails when a test step loses its one-thread cap or
  the zone step and its gate go, or the main test step its 15-minute timeout and its console log),
  `MatrixShape.cs` (fails when the test and AOT jobs lose a .NET 10 or .NET 11 leg or run a leg on the wrong runtime),
  `ComposeCoherence.cs` (the PostgreSQL image major and the two host ports are written in the compose files and
  must agree in CI and the development and demo documentation), `StageShape.cs` (fails when a CI job loses its stage, its `needs` or a
  gate step of its stage), `RetentionShape.cs` (fails when the retention workflow widens its triggers, its permissions
  or its steps, or gets a gate on its deletion), `RunRetention.cs` (the retention script itself) and `AppendOnlyLists.cs`
  (fails when a witness or allow-list file leaves `merge=union` or repeats an entry, see "Landing replays") and
  `TierOverlap.cs` (fails when a test is in both test tiers, see "Test tiers")
- `.github/workflows/ci.yml`: four ordered stages. Stage 1 runs the guards and a strict build; stage 2 builds and tests
  against the PostgreSQL of `tests/compose.yaml`, with the skip gate, once on .NET 10 and once on .NET 11; stage 3 packs
  with the consumer matrix and the guards that need the packages, and runs the NativeAOT smoke consumer on both
  runtimes; stage 4 runs the demo on SQLite (no service) and on PostgreSQL (the server of `demo/compose.yaml`)
- `.github/workflows/retention.yml`: after every finished `ci` run, it keeps the newest 20 workflow runs and
  deletes the older ones with their artifacts, with no manual step (see "Build, test, pack, demo")
- `demo/`: the demo, a consumer of the packages, with an `appsettings.json` block that names the provider and a
  `compose.yaml` for a throwaway PostgreSQL

## Publishing a release

Push a SemVer tag on a commit in `main`. For example, `git push origin v0.1.0` starts CI for that tag. After CI passes, **Publish release** verifies the tagged commit, packages the three NuGet packages, publishes them to nuget.org, and creates the GitHub release. A tag such as `v0.2.0-rc.1` produces a prerelease.

### One-time setup on nuget.org

1. In [Trusted Publishing](https://www.nuget.org/account/trustedpublishing), create a policy for owner `neemle`, repository `orm.lite`, and workflow file `release.yml`. Leave **Environment** empty.
2. Give the policy the **Push new packages and package versions** scope for `Neemle.OrmLite*` while bootstrapping the first release.
3. Set the GitHub Actions repository variable `NUGET_USER` to the nuget.org **profile name** of the person who created the policy. GitHub Actions uses the policy to obtain a short-lived publishing credential.

### Retry an existing tag

Run **Publish release** from `main` in the Actions tab and enter the existing tag, or run `gh workflow run release.yml --ref main -f tag=v0.1.0`. The workflow requires a successful push CI run for the same tag and commit. It skips NuGet versions already uploaded, so a partially completed publish can be retried.
