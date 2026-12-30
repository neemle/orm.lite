#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
// Step guard for job `test` of .github/workflows/ci.yml (ORML-52, ORML-56, ORML-78, ORML-79, ORML-592). Facts a green
// build must not lose: every `dotnet test` step is bounded by a step timeout of 1 to 25 minutes below the job's, with a
// console log that names the last test; the job's own timeout is at least 45 minutes (the cascade of steps needs it); the
// Integration tier is three steps (the consumer builds, the Postgres-named tests, every other test), each with a step
// timeout of 20 to 25 minutes and its own TRX `integration-<part>.trx` (the filters themselves are
// scripts/WorkflowShape.cs); each tier collects coverage in one dotnet-coverage server-mode session with cobertura
// output, every test step of the tier connected to it, then shutdown and the coverage gate in report mode, with no merge;
// every
// `dotnet test` step caps xUnit at one thread (the parallel run was killed for memory); the
// data-literal tests of the legacy suite and of each tier run once more under a non-UTC TZ, each with a TRX and a gate
// of its own and no coverage (the default UTC runner cannot tell the Local to UTC conversion of a moment from none); the Roslyn 4.14 harness of the Unit tier (ORML-356)
// is exactly one step with the TRX `unit-roslyn14.trx` and no filter, no PostgreSQL variable and no `if:`, followed by a
// gate on its own two lists. scripts/StageShape.cs requires the two steps that
// run this script in job static (stage 1); scripts/WorkflowShape.cs guards the rest of the shape of job test. The
// matrix itself (strategy, name, env) sits beside the steps and is read past, so each leg is judged as one job test.
//   dotnet run scripts/StepShape.cs -- check [<ci.yml>]    exit 0 pass, 1 shape failure, 2 usage
//   dotnet run scripts/StepShape.cs -- self-test           no workflow needed; every assertion has a negative case
// The reader knows the indentation ci.yml uses (job at 2, steps at 6, keys at 8) and fails closed on anything else.
using Case = (string Name, string Op, string A, string B, string Expect);
using Step = (
    System.Collections.Generic.Dictionary<string, string> Keys,
    System.Collections.Generic.Dictionary<string, string> Env);

const string OutputCheck = "dotnet run scripts/CapabilityCheck.cs -- output demo.log";

if (args.Length == 1 && args[0] == "self-test") return SelfTest();
if (args.Length is 1 or 2 && args[0] == "check") return Check(args.Length == 2 ? args[1] : ".github/workflows/ci.yml");
Console.Error.WriteLine("usage: StepShape.cs check [<ci.yml>] | self-test");
return 2;

int Check(string path)
{
    if (!File.Exists(path))
    {
        Console.Error.WriteLine("FAIL: the file " + path + " does not exist");
        return 1;
    }
    var fails = Judge(File.ReadAllText(path));
    foreach (var message in fails) Console.Error.WriteLine("FAIL: " + message);
    if (fails.Count == 0) Console.WriteLine("PASS: the thread cap, the zone step and its gate stand.");
    return fails.Count == 0 ? 0 : 1;
}

List<string> Judge(string text)
{
    var f = new List<string>();
    var lines = text.Split('\n').Select(l => l.TrimEnd('\r'))
        .Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')).ToList();
    var steps = ReadSteps(lines, "test", f);
    var runs = steps.Select(s => s.Keys.GetValueOrDefault("run") ?? "").ToList();
    if (!runs.Any(r => Has(r, "dotnet test"))) f.Add("job test has no step running `dotnet test`");
    foreach (var i in Enumerable.Range(0, runs.Count).Where(i => Has(runs[i], "dotnet test")))
        if (!Has(runs[i], "-- xUnit.MaxParallelThreads=1"))
            f.Add($"step {i + 1} runs dotnet test and lacks `-- xUnit.MaxParallelThreads=1`");
    // a crash or a hang must leave a mini dump in TestResults (a bare --blame-crash writes a full core dump, ORML-592 review F3)
    foreach (var i in Enumerable.Range(0, runs.Count).Where(i => Has(runs[i], "dotnet test")))
        Need(runs[i], $"step {i + 1} (a dotnet test step)", ["--blame-crash-dump-type mini", "--blame-hang-dump-type mini"], f);
    var zones = Enumerable.Range(0, steps.Count).Where(i => steps[i].Env.ContainsKey("TZ")).ToList();
    if (lines.Count(l => l.TrimStart().StartsWith("TZ:", StringComparison.Ordinal)) != zones.Count)
        f.Add("TZ is set outside the env of a step of job test");
    if (zones.Count != 3) f.Add($"job test must have exactly three steps with env TZ, it has {zones.Count}");
    else Zones(steps, runs, zones, f);
    Harness(steps, runs, f);
    Sessions(steps, runs, f);
    foreach (var i in Enumerable.Range(0, runs.Count).Where(i => Has(runs[i], "dotnet test") && !zones.Contains(i)))
        MainStep(lines, steps[i], (i + 1, runs[i]), f);
    Cascade(lines, steps, runs, f);
    DemoLegs(lines, f);
    return f;
}

// ---- reading: the steps of job `test`, each as its keys (a block scalar or a mapping joined) and its env ----

bool Has(string text, string token) => text.Contains(token, StringComparison.Ordinal);

int Indent(string line) => line.Length - line.TrimStart(' ').Length;

List<string> Region(List<string> lines, string header, int indent)
{
    var start = lines.FindIndex(l => l == header);
    var body = new List<string>();
    if (start < 0) return body;
    foreach (var l in lines.Skip(start + 1))
    {
        if (Indent(l) <= indent) break;
        body.Add(l);
    }
    return body;
}

List<Step> ReadSteps(List<string> lines, string job, List<string> f)
{
    var steps = new List<Step>();
    string? open = null;
    foreach (var raw in Region(Region(lines, "  " + job + ":", 2), "    steps:", 4))
    {
        var dash = raw.StartsWith("      - ", StringComparison.Ordinal);
        if (dash) steps.Add((new Dictionary<string, string>(), new Dictionary<string, string>()));
        var line = dash ? "        " + raw[8..] : raw;
        if (steps.Count == 0) f.Add("cannot be read as a step: " + raw.Trim());
        else if (Indent(line) == 8) open = ReadKey(steps[^1], line.Trim(), f);
        else if (Indent(line) > 8 && open is not null) Child(steps[^1], open, line.Trim());
        else f.Add("cannot be read: " + raw.Trim());
    }
    if (steps.Count == 0) f.Add($"job {job} has no steps at `  {job}:` / `    steps:` / `      - `");
    return steps;
}

string? ReadKey(Step step, string text, List<string> f)
{
    var colon = text.IndexOf(':');
    if (colon <= 0)
    {
        f.Add("cannot be read as `key: value`: " + text);
        return null;
    }
    var value = text[(colon + 1)..].Trim();
    var opens = value.Length == 0 || value[0] is '>' or '|';
    step.Keys[text[..colon]] = opens ? "" : value;
    return opens ? text[..colon] : null;
}

void Child(Step step, string key, string text)
{
    var colon = text.IndexOf(':');
    if (key == "env" && colon > 0) step.Env[text[..colon]] = text[(colon + 1)..].Trim();
    else step.Keys[key] = (step.Keys.GetValueOrDefault(key, "") + " " + text).Trim();
}

void DemoLegs(List<string> lines, List<string> f)
{
    foreach (var job in new[] { "demo-sqlite", "demo-postgres" })
    {
        var own = ReadSteps(lines, job, f).Where(s => s.Keys.GetValueOrDefault("run") == OutputCheck).ToList();
        if (own.Count != 1)
            f.Add($"job {job} must have exactly one step running only `{OutputCheck}`, it has {own.Count}");
        else if (own[0].Keys.ContainsKey("if")) f.Add($"job {job}: the output check step has an `if:`");
    }
}

// ---- assertions on the zone step and its gate ----

void Zones(List<Step> steps, List<string> runs, List<int> zones, List<string> f)
{
    const string filter = "--filter \"FullyQualifiedName~DataLiteral|FullyQualifiedName~LocalZoneInForce\"";
    var unit = zones.Where(i => Has(runs[i], "dotnet test tests/Unit/")).ToList();
    var integration = zones.Where(i => Has(runs[i], "dotnet test tests/Integration/")).ToList();
    var legacy = zones.Except(unit).Except(integration).ToList();
    var kinds = new (string Who, List<int> Found, string Trx, string After, string Lists, string[] Tokens)[]
    {
        ("zone", legacy, "zone", "tests", "the main run", ["--filter"]),
        ("Unit zone", unit, "unit-zone", "unit", "the Unit tier", [filter, "--results-directory TestResults"]),
        ("Integration zone", integration, "integration-zone", "integration-rest", "the Integration tier",
            [filter, "--results-directory TestResults"]),
    };
    foreach (var kind in kinds)
        if (kind.Found.Count != 1)
            f.Add($"job test must have exactly one {kind.Who} step, it has {kind.Found.Count}");
        else Zone(steps, runs, kind.Found[0], (kind.Who, kind.Trx, kind.After, kind.Lists, kind.Tokens), f);
}

void Zone(List<Step> steps, List<string> runs, int zone,
    (string Who, string Trx, string After, string Lists, string[] Tokens) kind, List<string> f)
{
    var name = steps[zone].Env["TZ"];
    if (new[] { "", "UTC", "Etc/UTC", "GMT" }.Contains(name)) f.Add($"the zone step sets TZ to `{name}`, which is UTC");
    var who = $"the {kind.Who} step";
    var gate = runs.FindIndex(zone + 1, r => Has(r, $"check TestResults/{kind.Trx}.trx"));
    var main = runs.FindIndex(r => Has(r, $"check TestResults/{kind.After}.trx"));
    if (gate < 0) f.Add($"no step after {who} runs `check TestResults/{kind.Trx}.trx`");
    if (zone < main) f.Add($"{who} must come after the skip gate step of {kind.Lists}");
    Need(runs[zone], who, ["dotnet test", "--no-build", $"LogFileName={kind.Trx}.trx", .. kind.Tokens], f);
    if (Has(runs[zone], "dotnet-coverage")) f.Add($"{who} runs under dotnet-coverage, but a zone re-run collects none");
    if (gate >= 0)
        Need(runs[gate], $"the {kind.Who} gate step",
            [$"tests/{kind.Trx}-allowlist.txt", $"--require-postgres tests/{kind.Trx}-witness.txt"], f);
    foreach (var s in new[] { zone, gate }.Where(s => s >= 0 && steps[s].Keys.ContainsKey("if")))
        f.Add($"step {s + 1}: a zone step has an `if:`");
}

// ---- assertions on the Roslyn 4.14 harness step and its gate (ORML-356) ----
// The thread cap, the dump types, the console logger and the step timeout are read for every `dotnet test` step above,
// so only what no other loop reads is here: the one step with its own TRX, after the Unit tier and its gate, the blame
// flags (the loop above pins their dump types only), no filter (a filter would hide tests from a gate that cannot see
// them), no PostgreSQL variable, no `if:`, and the gate after it on its own two lists.

void Harness(List<Step> steps, List<string> runs, List<string> f)
{
    const string trx = "LogFileName=unit-roslyn14.trx";
    var own = Enumerable.Range(0, runs.Count).Where(i => Has(runs[i], trx)).ToList();
    if (own.Count != 1) f.Add($"job test must have exactly one step with `{trx}` (the Roslyn 4.14 harness), it has {own.Count}");
    else
    {
        var step = own[0];
        Need(runs[step], "the harness step", ["dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/", "--no-build",
            "--results-directory TestResults", "--blame-crash", "--blame-hang-timeout"], f);
        // the harness is a Unit-tier project and runs after the Unit tier and its gate (docs/development.md: "after the Unit tier"),
        // so a red Unit tier stops the job before the harness and the cascade reads in the order of its tiers
        var unitGate = runs.FindIndex(r => Has(r, "check TestResults/unit.trx"));
        if (unitGate < 0 || unitGate > step)
            f.Add("the harness step must come after the skip gate step of the Unit tier (`check TestResults/unit.trx`)");
        if (Has(runs[step], "--filter")) f.Add("the harness step must not use --filter (a filter would hide tests from its gate)");
        if (steps[step].Env.ContainsKey("ORMLITE_TEST_POSTGRES"))
            f.Add("the harness step sets ORMLITE_TEST_POSTGRES, which a step that runs on doubles must not");
        if (steps[step].Keys.ContainsKey("if")) f.Add($"step {step + 1}: the harness step has an `if:`");
    }
    var gate = runs.FindIndex(own.Count == 1 ? own[0] + 1 : 0, r => Has(r, "check TestResults/unit-roslyn14.trx"));
    if (gate < 0) f.Add("no step after the harness step runs `check TestResults/unit-roslyn14.trx`");
    else
    {
        Need(runs[gate], "the harness gate step",
            ["tests/unit-roslyn14-allowlist.txt", "--require-postgres tests/unit-roslyn14-witness.txt"], f);
        if (steps[gate].Keys.ContainsKey("if")) f.Add($"step {gate + 1}: the harness gate step has an `if:`");
    }
}

void Need(string run, string who, string[] tokens, List<string> f)
{
    foreach (var token in tokens.Where(t => !Has(run, t))) f.Add(who + " lacks `" + token + "`");
}

// ---- assertions on the main test step: a stall fails the step, and the log names the last test (ORML-78) ----

int Minutes(string? value) => int.TryParse(value, out var minutes) ? minutes : -1;

void MainStep(List<string> lines, Step step, (int Number, string Run) at, List<string> f)
{
    var jobLine = Region(lines, "  test:", 2)
        .FirstOrDefault(l => l.StartsWith("    timeout-minutes:", StringComparison.Ordinal));
    var job = Minutes(jobLine?.Split(':')[1].Trim());
    var own = Minutes(step.Keys.GetValueOrDefault("timeout-minutes"));
    if (own is < 1 or > 25)
        f.Add($"step {at.Number} (a test step) needs a numeric `timeout-minutes` of 1 to 25, it has `{own}`");
    else if (job <= own)
        f.Add($"step {at.Number}: its timeout-minutes {own} must be below the timeout-minutes of job test ({job})");
    if (!Has(at.Run, "--logger \"console;verbosity=detailed\""))
        f.Add($"step {at.Number} (a test step) lacks `--logger \"console;verbosity=detailed\"`");
}

// ---- assertions on the cascade: the three Integration parts (ORML-592) ----

void Cascade(List<string> lines, List<Step> steps, List<string> runs, List<string> f)
{
    var jobLine = Region(lines, "  test:", 2)
        .FirstOrDefault(l => l.StartsWith("    timeout-minutes:", StringComparison.Ordinal));
    var job = Minutes(jobLine?.Split(':')[1].Trim());
    if (job < 45) f.Add($"the timeout-minutes of job test must be at least 45 (the cascade of steps needs it), it is {job}");
    var parts = new[] { "consumer", "postgres", "rest" };
    var at = parts.Select(p => runs.FindIndex(r => Has(r, $"LogFileName=integration-{p}.trx"))).ToArray();
    for (var k = 0; k < parts.Length; k++)
    {
        var who = $"the Integration part {k + 1} of 3 ({parts[k]})";
        if (at[k] < 0)
        {
            f.Add($"no step has `LogFileName=integration-{parts[k]}.trx`, so {who} is missing");
            continue;
        }
        var own = Minutes(steps[at[k]].Keys.GetValueOrDefault("timeout-minutes"));
        if (own is < 20 or > 25)
            f.Add($"step {at[k] + 1} ({who}) needs a numeric `timeout-minutes` of 20 to 25, it has `{own}`");
        Need(runs[at[k]], $"step {at[k] + 1} ({who})", ["dotnet-coverage connect integration ", "--no-build", "--filter"], f);
    }
}

// ---- assertions on the coverage session of each tier: start, connect per test step, shutdown, gate, no merge ----

void Sessions(List<Step> steps, List<string> runs, List<string> f)
{
    var all = Enumerable.Range(0, runs.Count).ToList();
    foreach (var i in all.Where(i => Has(runs[i], "dotnet-coverage merge")))
        f.Add($"step {i + 1} runs `dotnet-coverage merge`, but the session of a tier writes its one cobertura file");
    foreach (var i in all.Where(i => Has(runs[i], "dotnet-coverage collect")
        && !Has(runs[i], "--session-id unit ") && !Has(runs[i], "--session-id integration ")))
        f.Add($"step {i + 1} runs `dotnet-coverage collect` and starts the session of no tier");
    foreach (var (tier, folder) in new[] { ("unit", "tests/Unit/"), ("integration", "tests/Integration/") })
    {
        var tests = all.Where(i => !steps[i].Env.ContainsKey("TZ") && (Has(runs[i], "dotnet test " + folder)
            || Has(runs[i], "LogFileName=" + tier + "-"))).ToList();
        var starts = all.Where(i => Has(runs[i], "--session-id " + tier + " ")).ToList();
        var shutdown = ".tools/dotnet-coverage shutdown " + tier;
        var ends = all.Where(i => runs[i] == shutdown).ToList();
        var report = $"dotnet run scripts/CoverageGate.cs -- check TestResults/{tier}.cobertura.xml --tier {tier} --mode report";
        var gates = all.Where(i => runs[i] == report).ToList();
        if (starts.Count != 1)
            f.Add($"job test must have exactly one step starting the coverage session `{tier}`, it has {starts.Count}");
        else
            Need(runs[starts[0]], $"the {tier} session step", ["dotnet-coverage collect", "--server-mode", "--background",
                $"--settings tests/{tier}-coverage.xml", "--output-format cobertura",
                $"--output TestResults/{tier}.cobertura.xml"], f);
        if (ends.Count != 1) f.Add($"job test must have exactly one step `{shutdown}`, it has {ends.Count}");
        if (gates.Count != 1) f.Add($"job test must have exactly one step `{report}`, it has {gates.Count}");
        foreach (var i in tests)
            Need(runs[i], $"step {i + 1} (a {tier} test step)", [$"dotnet-coverage connect {tier} "], f);
        if (starts.Count == 1 && ends.Count == 1 && tests.Any(i => i < starts[0] || i > ends[0]))
            f.Add($"every {tier} test step must run between the start and the shutdown of the {tier} session");
        if (ends.Count == 1 && gates.Count == 1 && gates[0] < ends[0])
            f.Add($"the {tier} coverage report must come after the shutdown of the {tier} session");
        foreach (var i in starts.Concat(ends).Concat(gates).Where(i => steps[i].Keys.ContainsKey("if")))
            f.Add($"step {i + 1}: a step of the {tier} coverage session has an `if:`");
        if (starts.Count == 1 && steps[starts[0]].Keys.GetValueOrDefault("id") != $"{tier}-session")
            f.Add($"the step starting the {tier} session needs `id: {tier}-session`");
        if (ends.Count == 1 && steps[ends[0]].Keys.GetValueOrDefault("id") != $"{tier}-shutdown")
            f.Add($"the step ending the {tier} session needs `id: {tier}-shutdown`");
        FailedEnd(steps, runs, (tier, ends), f);
    }
}

void FailedEnd(List<Step> steps, List<string> runs, (string Tier, List<int> Ends) session, List<string> f)
{
    var (tier, ends) = session;
    var command = "./.tools/dotnet-coverage shutdown " + tier;
    var condition = $"(failure() || cancelled()) && steps.{tier}-session.outcome != 'skipped'"
        + $" && steps.{tier}-shutdown.outcome != 'success'";
    var found = Enumerable.Range(0, runs.Count).Where(i => runs[i] == command).ToList();
    if (found.Count != 1 || steps[found[0]].Keys.GetValueOrDefault("if") != condition
        || (ends.Count == 1 && found[0] < ends[0]))
        f.Add($"job test must end the {tier} session on failure too, and on cancel: one step `{command}` with "
            + $"`if: {condition}`, after the normal shutdown");
}

// ---- self-test: a passing fixture, and one mutated negative per assertion ----

string Good() => """
name: ci
jobs:
  test:
    name: 2 test (.NET ${{ matrix.dotnet }})
    needs: static
    runs-on: ubuntu-latest
    timeout-minutes: 60
    strategy:
      fail-fast: false
      matrix:
        include:
          - dotnet: 10.0.x
            roll-forward: Minor
    env:
      DOTNET_ROLL_FORWARD: ${{ matrix.roll-forward }}
    steps:
      - run: .tools/dotnet-coverage collect --server-mode --background --session-id unit --settings tests/unit-coverage.xml --output-format cobertura --output TestResults/unit.cobertura.xml
        id: unit-session
      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: ${{ matrix.dotnet }}
      - run: dotnet build X
      - name: Test
        timeout-minutes: 15
        env:
          ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres
        run: >-
          dotnet test X --no-build --logger "trx;LogFileName=tests.trx" --logger "console;verbosity=detailed"
          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 10m --blame-hang-dump-type mini
          -- xUnit.MaxParallelThreads=1
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w
      - name: Zone
        env:
          TZ: Pacific/Auckland
        run: >-
          dotnet test X --no-build --filter DataLiteral --logger "trx;LogFileName=zone.trx"
          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 10m --blame-hang-dump-type mini
          -- xUnit.MaxParallelThreads=1
      - run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/zone.trx tests/zone-allowlist.txt
          --require-postgres tests/zone-witness.txt
      - name: Unit
        timeout-minutes: 10
        run: >-
          .tools/dotnet-coverage connect unit
          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj -c Release --no-build
          --logger "trx;LogFileName=unit.trx" --logger "console;verbosity=detailed"
          --results-directory TestResults
          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini
          -- xUnit.MaxParallelThreads=1
      - run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/unit.trx tests/unit-allowlist.txt
          --require-postgres tests/unit-witness.txt
      - name: Harness
        timeout-minutes: 10
        run: >-
          .tools/dotnet-coverage connect unit
          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj -c Release --no-build
          --logger "trx;LogFileName=unit-roslyn14.trx" --logger "console;verbosity=detailed"
          --results-directory TestResults
          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini
          -- xUnit.MaxParallelThreads=1
      - run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx tests/unit-roslyn14-allowlist.txt
          --require-postgres tests/unit-roslyn14-witness.txt
      - run: .tools/dotnet-coverage shutdown unit
        id: unit-shutdown
      - run: dotnet run scripts/CoverageGate.cs -- check TestResults/unit.cobertura.xml --tier unit --mode report
      - name: UnitZone
        env:
          TZ: Pacific/Auckland
        run: >-
          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj -c Release --no-build
          --filter "FullyQualifiedName~DataLiteral|FullyQualifiedName~LocalZoneInForce"
          --logger "trx;LogFileName=unit-zone.trx" --results-directory TestResults
          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini
          -- xUnit.MaxParallelThreads=1
      - name: UnitZoneGate
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/unit-zone.trx tests/unit-zone-allowlist.txt
          --require-postgres tests/unit-zone-witness.txt
      - run: .tools/dotnet-coverage collect --server-mode --background --session-id integration --settings tests/integration-coverage.xml --output-format cobertura --output TestResults/integration.cobertura.xml
        id: integration-session
      - name: IntegrationConsumer
        timeout-minutes: 25
        env:
          ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres
        run: >-
          .tools/dotnet-coverage connect integration
          'dotnet test I --no-build --filter F --logger "trx;LogFileName=integration-consumer.trx"
          --logger "console;verbosity=detailed" --blame-crash --blame-crash-dump-type mini
          --blame-hang-timeout 5m --blame-hang-dump-type mini -- xUnit.MaxParallelThreads=1'
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-consumer.trx a --require-postgres b
      - name: IntegrationPostgres
        timeout-minutes: 25
        env:
          ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres
        run: >-
          .tools/dotnet-coverage connect integration
          'dotnet test I --no-build --filter F --logger "trx;LogFileName=integration-postgres.trx"
          --logger "console;verbosity=detailed" --blame-crash --blame-crash-dump-type mini
          --blame-hang-timeout 5m --blame-hang-dump-type mini -- xUnit.MaxParallelThreads=1'
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-postgres.trx a --require-postgres b
      - name: IntegrationRest
        timeout-minutes: 25
        env:
          ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres
        run: >-
          .tools/dotnet-coverage connect integration
          'dotnet test I --no-build --filter F --logger "trx;LogFileName=integration-rest.trx"
          --logger "console;verbosity=detailed" --blame-crash --blame-crash-dump-type mini
          --blame-hang-timeout 5m --blame-hang-dump-type mini -- xUnit.MaxParallelThreads=1'
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-rest.trx a --require-postgres b
      - run: .tools/dotnet-coverage shutdown integration
        id: integration-shutdown
      - run: dotnet run scripts/CoverageGate.cs -- check TestResults/integration.cobertura.xml --tier integration --mode report
      - name: IntegrationZone
        env:
          TZ: Pacific/Auckland
          ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres
        run: >-
          dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj --no-build
          --filter "FullyQualifiedName~DataLiteral|FullyQualifiedName~LocalZoneInForce"
          --logger "trx;LogFileName=integration-zone.trx" --results-directory TestResults
          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini
          -- xUnit.MaxParallelThreads=1
      - name: IntegrationZoneGate
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/integration-zone.trx tests/integration-zone-allowlist.txt
          --require-postgres tests/integration-zone-witness.txt
      - name: UnitFailed
        if: (failure() || cancelled()) && steps.unit-session.outcome != 'skipped' && steps.unit-shutdown.outcome != 'success'
        run: ./.tools/dotnet-coverage shutdown unit
      - name: IntegrationFailed
        if: (failure() || cancelled()) && steps.integration-session.outcome != 'skipped' && steps.integration-shutdown.outcome != 'success'
        run: ./.tools/dotnet-coverage shutdown integration
      - name: Keep
        if: always()
        uses: actions/upload-artifact@v7
        with:
          name: test-results-${{ matrix.dotnet }}
          path: TestResults
          retention-days: 7
  package:
    runs-on: ubuntu-latest
    steps:
      - run: echo done
  demo-sqlite:
    runs-on: ubuntu-latest
    steps:
      - name: OutputSqlite
        run: dotnet run scripts/CapabilityCheck.cs -- output demo.log
  demo-postgres:
    runs-on: ubuntu-latest
    steps:
      - name: OutputPostgres
        run: dotnet run scripts/CapabilityCheck.cs -- output demo.log
""";

string Apply(string text, Case c)
{
    var lines = text.Split('\n').ToList();
    var at = lines.FindIndex(l => l.Contains(c.A, StringComparison.Ordinal));
    if (c.Op == "sub") return text.Replace(c.A, c.B, StringComparison.Ordinal);
    if (at < 0) return text;
    if (c.Op == "drop") return string.Join('\n', lines.Where(l => !l.Contains(c.A, StringComparison.Ordinal)));
    if (c.Op == "cut") lines.RemoveRange(at, lines.FindIndex(at + 1, l => l.Contains(c.B, StringComparison.Ordinal)) - at);
    if (c.Op == "beforestep")
    {
        var end = at + 1;
        while (end < lines.Count && lines[end].StartsWith("        ", StringComparison.Ordinal)) end++;
        var step = lines.GetRange(at, end - at);
        lines.RemoveRange(at, end - at);
        lines.InsertRange(lines.FindIndex(l => l.Contains(c.B, StringComparison.Ordinal)), step);
    }
    if (c.Op == "ins") lines.Insert(at + 1, c.B);
    if (c.Op != "before") return string.Join('\n', lines);
    var moved = lines[at];
    lines.RemoveAt(at);
    lines.Insert(lines.FindIndex(l => l.Contains(c.B, StringComparison.Ordinal)), moved);
    return string.Join('\n', lines);
}

bool Holds(Case c)
{
    var mutated = Apply(Good(), c);
    var fails = Judge(mutated);
    var ok = mutated != Good()
        && (c.Expect.Length == 0 ? fails.Count == 0 : fails.Any(m => m.Contains(c.Expect, StringComparison.Ordinal)));
    if (!ok)
        Console.Error.WriteLine($"SELF-TEST FAIL: {c.Name}: expected `{c.Expect}`, applied: {mutated != Good()}, got: "
            + (fails.Count == 0 ? "none" : string.Join(" | ", fails)));
    return ok;
}

int SelfTest()
{
    var good = Judge(Good());
    if (good.Count > 0) Console.Error.WriteLine("SELF-TEST FAIL: the fixture is refused: " + string.Join(" | ", good));
    var cases = CaseTable();
    var failed = cases.Count(c => !Holds(c)) + (good.Count > 0 ? 1 : 0);
    Console.WriteLine("self-test: 1 passing fixture and " + cases.Count + " mutated cases, " + failed + " failed");
    return failed == 0 ? 0 : 1;
}

// a case is name ~ operation ~ operand a ~ operand b ~ expected failure. The operations: sub (replace a by b), drop
// (remove the lines with a), ins (add the line b after the line with a) and before (move the line with a before the
// line with b).
List<Case> CaseTable() =>
    """
    no thread cap~sub~ -- xUnit.MaxParallelThreads=1~~lacks `-- xUnit.MaxParallelThreads=1`
    a thread cap of two~sub~MaxParallelThreads=1~MaxParallelThreads=2~lacks `-- xUnit.MaxParallelThreads=1`
    no test step~sub~dotnet test~dotnet echo~has no step running `dotnet test`
    no zone step~sub~TZ: Pacific/Auckland~ZONE: Pacific/Auckland~exactly three steps with env TZ
    zone set to UTC~sub~TZ: Pacific/Auckland~TZ: UTC~sets TZ to `UTC`
    zone on the main step too~ins~ORMLITE_TEST_POSTGRES:~          TZ: Pacific/Auckland~exactly three steps with env TZ
    no Unit zone step~cut~- name: UnitZone~session-id integration~exactly three steps with env TZ
    no Integration zone step~cut~- name: IntegrationZone~- name: Keep~exactly three steps with env TZ
    a second Unit zone step for the Integration one~sub~dotnet test tests/Integration/~dotnet test tests/Unit/~exactly one Unit zone step, it has 2
    no Unit zone gate~drop~check TestResults/unit-zone.trx~~no step after the Unit zone step runs
    no Integration zone gate~drop~check TestResults/integration-zone.trx~~no step after the Integration zone step runs
    the Unit zone before the Unit gate~beforestep~- name: UnitZone~- name: Unit~the Unit zone step must come after
    the Integration zone before the Integration gates~beforestep~- name: IntegrationZone~- name: IntegrationRest~the Integration zone step must come after
    a Unit zone filter without the zone name~sub~|FullyQualifiedName{T}LocalZoneInForce"\n          --logger "trx;LogFileName=unit-zone~"\n          --logger "trx;LogFileName=unit-zone~the Unit zone step lacks `--filter
    an Integration zone filter without the literal name~sub~"FullyQualifiedName{T}DataLiteral|FullyQualifiedName{T}LocalZoneInForce"\n          --logger "trx;LogFileName=integration-zone~"FullyQualifiedName{T}LocalZoneInForce"\n          --logger "trx;LogFileName=integration-zone~the Integration zone step lacks `--filter
    a Unit zone step on the Unit TRX~sub~LogFileName=unit-zone.trx~LogFileName=unit-z.trx~the Unit zone step lacks `LogFileName=unit-zone.trx`
    a Unit zone step under coverage~sub~run: >-\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj -c Release --no-build\n          --filter~run: >-\n          .tools/dotnet-coverage connect unit\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj -c Release --no-build\n          --filter~the Unit zone step runs under dotnet-coverage
    the Unit zone gate without the allow-list~sub~tests/unit-zone-allowlist.txt~x.txt~lacks `tests/unit-zone-allowlist.txt`
    the Integration zone gate without the witnesses~sub~ --require-postgres tests/integration-zone-witness.txt~~lacks `--require-postgres tests/integration-zone-witness.txt`
    an if on the Unit zone step~ins~- name: UnitZone~        if: always()~a zone step has an `if:`
    zone at job level~ins~    runs-on: ubuntu-latest~    env:\n      TZ: Pacific/Auckland~TZ is set outside the env
    no zone gate~drop~check TestResults/zone.trx~~no step after the zone step runs
    zone step before the skip gate~before~--require-postgres w~- run: >-~after the skip gate step
    zone step without a filter~sub~ --filter DataLiteral~~lacks `--filter`
    zone step on the main TRX~sub~LogFileName=zone.trx~LogFileName=tests.trx~lacks `LogFileName=zone.trx`
    zone gate without the allow-list~sub~tests/zone-allowlist.txt~x.txt~lacks `tests/zone-allowlist.txt`
    zone gate without the witnesses~sub~ --require-postgres tests/zone-witness.txt~~lacks `--require-postgres tests/z
    an if on the zone step~ins~TZ: Pacific/Auckland~        if: always()~a zone step has an `if:`
    no step timeout~drop~timeout-minutes: 15~~needs a numeric `timeout-minutes` of 1 to 25
    a step timeout of twenty-six~sub~timeout-minutes: 15~timeout-minutes: 26~needs a numeric `timeout-minutes` of 1 to 25
    a step timeout of sixteen is allowed now~sub~timeout-minutes: 15~timeout-minutes: 16~
    a step timeout that is no number~sub~timeout-minutes: 15~timeout-minutes: soon~needs a numeric `timeout-minutes`
    a job timeout below the step timeout~sub~timeout-minutes: 60~timeout-minutes: 10~must be below the timeout-minutes
    no job timeout~drop~timeout-minutes: 60~~must be below the timeout-minutes of job test (-1)
    a job timeout of thirty~sub~timeout-minutes: 60~timeout-minutes: 30~the timeout-minutes of job test must be at least 45
    a job timeout below a part timeout~sub~timeout-minutes: 60~timeout-minutes: 24~must be below the timeout-minutes of job test (24)
    the consumer part has no TRX of its own~drop~LogFileName=integration-consumer.trx~~no step has `LogFileName=integration-consumer.trx`
    the Postgres part has no TRX of its own~sub~LogFileName=integration-postgres.trx~LogFileName=integration.trx~no step has `LogFileName=integration-postgres.trx`
    the rest part has no TRX of its own~sub~LogFileName=integration-rest.trx~LogFileName=tier.trx~no step has `LogFileName=integration-rest.trx`
    the Postgres part timeout of nineteen~sub~- name: IntegrationPostgres\n        timeout-minutes: 25~- name: IntegrationPostgres\n        timeout-minutes: 19~needs a numeric `timeout-minutes` of 20 to 25
    the rest part timeout of twenty-six~sub~- name: IntegrationRest\n        timeout-minutes: 25~- name: IntegrationRest\n        timeout-minutes: 26~needs a numeric `timeout-minutes` of 20 to 25
    the consumer part without a timeout~sub~- name: IntegrationConsumer\n        timeout-minutes: 25~- name: IntegrationConsumer~needs a numeric `timeout-minutes` of 20 to 25
    a part without coverage settings~sub~--settings tests/integration-coverage.xml~~lacks `--settings tests/integration-coverage.xml`
    a part without dotnet-coverage~sub~.tools/dotnet-coverage collect~.tools/other collect~lacks `dotnet-coverage collect`
    a part without a connect~sub~.tools/dotnet-coverage connect integration~.tools/other connect integration~lacks `dotnet-coverage connect integration `
    a part connected to the session of the other tier~sub~connect integration\n          'dotnet test I --no-build --filter F --logger "trx;LogFileName=integration-rest.trx"~connect unit\n          'dotnet test I --no-build --filter F --logger "trx;LogFileName=integration-rest.trx"~lacks `dotnet-coverage connect integration `
    a part without a filter~sub~ --filter F~~lacks `--filter`
    the crash dump is a full core dump~sub~ --blame-crash-dump-type mini~~lacks `--blame-crash-dump-type mini`
    the hang dump is a full core dump~sub~ --blame-hang-dump-type mini~~lacks `--blame-hang-dump-type mini`
    the zone step lacks the hang dump type~sub~--blame-hang-timeout 10m --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-~--blame-hang-timeout 10m\n          -- xUnit.MaxParallelThreads=1\n      - run: >-~lacks `--blame-hang-dump-type mini`
    a part without --no-build~sub~I --no-build --filter F --logger "trx;LogFileName=integration-postgres.trx"~I --filter F --logger "trx;LogFileName=integration-postgres.trx"~lacks `--no-build`
    no integration shutdown~drop~shutdown integration~~exactly one step `.tools/dotnet-coverage shutdown integration`
    a session that writes another file~sub~--output TestResults/integration.cobertura.xml~--output TestResults/x.xml~lacks `--output TestResults/integration.cobertura.xml`
    a session that writes another format~sub~--output-format cobertura --output TestResults/integration~--output-format coverage --output TestResults/integration~lacks `--output-format cobertura`
    a part left out of the session~before~shutdown integration~- name: IntegrationRest~every integration test step must run between
    the integration shutdown before the parts~before~shutdown integration~- name: IntegrationConsumer~every integration test step must run between
    an if on the integration shutdown~sub~- run: .tools/dotnet-coverage shutdown integration~- if: always()\n        run: .tools/dotnet-coverage shutdown integration~a step of the integration coverage session has an `if:`
    a merge beside the session~ins~shutdown integration~      - run: .tools/dotnet-coverage merge a b~runs `dotnet-coverage merge`
    a collect of its own on a step~ins~shutdown integration~      - run: .tools/dotnet-coverage collect X~starts the session of no tier
    no unit session~drop~--session-id unit ~~exactly one step starting the coverage session `unit`
    a unit session not in server mode~sub~--server-mode --background --session-id unit~--background --session-id unit~lacks `--server-mode`
    a unit session in the foreground~sub~--background --session-id unit~--session-id unit~lacks `--background`
    a unit session without its settings~sub~--settings tests/unit-coverage.xml~~lacks `--settings tests/unit-coverage.xml`
    a Unit step without a connect~sub~connect unit\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/~exec\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/~lacks `dotnet-coverage connect unit `
    a harness step without a connect~sub~connect unit\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/~exec\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/~lacks `dotnet-coverage connect unit `
    no unit shutdown~drop~shutdown unit~~exactly one step `.tools/dotnet-coverage shutdown unit`
    a Unit step after the unit shutdown~before~shutdown unit~- name: Unit~every unit test step must run between
    no unit coverage report~drop~CoverageGate.cs -- check TestResults/unit~~--tier unit --mode report`, it has 0
    a report in another mode~sub~--tier integration --mode report~--tier integration --mode hard~--tier integration --mode report`, it has 0
    a masked unit report~sub~--tier unit --mode report~--tier unit --mode report || true~--tier unit --mode report`, it has 0
    a unit report before the shutdown~before~CoverageGate.cs -- check TestResults/unit~shutdown unit~the unit coverage report must come after
    no console logger~sub~ --logger "console;verbosity=detailed"~~lacks `--logger "console;verbosity=detailed"`
    no harness step~drop~LogFileName=unit-roslyn14.trx~~exactly one step with `LogFileName=unit-roslyn14.trx`
    a second harness step~sub~      - name: IntegrationConsumer~      - name: Again\n        run: dotnet test X --logger "trx;LogFileName=unit-roslyn14.trx"\n      - name: IntegrationConsumer~exactly one step with `LogFileName=unit-roslyn14.trx`
    no harness gate~drop~check TestResults/unit-roslyn14.trx~~no step after the harness step runs
    a harness gate before its step~sub~      - name: Harness\n        timeout-minutes: 10\n        run: >-\n          .tools/dotnet-coverage connect unit\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj -c Release --no-build\n          --logger "trx;LogFileName=unit-roslyn14.trx" --logger "console;verbosity=detailed"\n          --results-directory TestResults\n          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx tests/unit-roslyn14-allowlist.txt\n          --require-postgres tests/unit-roslyn14-witness.txt\n~      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx tests/unit-roslyn14-allowlist.txt\n          --require-postgres tests/unit-roslyn14-witness.txt\n      - name: Harness\n        timeout-minutes: 10\n        run: >-\n          .tools/dotnet-coverage connect unit\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj -c Release --no-build\n          --logger "trx;LogFileName=unit-roslyn14.trx" --logger "console;verbosity=detailed"\n          --results-directory TestResults\n          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n~no step after the harness step runs
    the thread cap off the harness step only~sub~--blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx~--blame-hang-dump-type mini\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx~step 10 runs dotnet test and lacks `-- xUnit.MaxParallelThreads=1`
    the harness TRX renamed~sub~LogFileName=unit-roslyn14.trx~LogFileName=unit-r14.trx~exactly one step with `LogFileName=unit-roslyn14.trx`
    the harness allow-list renamed~sub~tests/unit-roslyn14-allowlist.txt~tests/unit-allowlist.txt~lacks `tests/unit-roslyn14-allowlist.txt`
    the harness witness list renamed~sub~--require-postgres tests/unit-roslyn14-witness.txt~--require-postgres tests/unit-witness.txt~lacks `--require-postgres tests/unit-roslyn14-witness.txt`
    the harness gate without --require-postgres~sub~          --require-postgres tests/unit-roslyn14-witness.txt~          tests/unit-roslyn14-witness.txt~lacks `--require-postgres tests/unit-roslyn14-witness.txt`
    a filter on the harness step~sub~LogFileName=unit-roslyn14.trx"~LogFileName=unit-roslyn14.trx" --filter X~the harness step must not use --filter
    no --no-build on the harness step~sub~Roslyn14.csproj -c Release --no-build~Roslyn14.csproj -c Release~the harness step lacks `--no-build`
    no results directory on the harness step~sub~--logger "console;verbosity=detailed"\n          --results-directory TestResults\n          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m~--logger "console;verbosity=detailed"\n          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m~the harness step lacks `--results-directory TestResults`
    the harness step on another project~sub~tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj~tests/Unit/Other/Other.csproj~the harness step lacks `dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/`
    the PostgreSQL variable on the harness step~ins~- name: Harness~        env:\n          ORMLITE_TEST_POSTGRES: Host=a~the harness step sets ORMLITE_TEST_POSTGRES
    an if on the harness step~ins~- name: Harness~        if: always()~the harness step has an `if:`
    an if on the harness gate~sub~      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx~      - if: false\n        run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx~the harness gate step has an `if:`
    no step timeout on the harness step~sub~- name: Harness\n        timeout-minutes: 10~- name: Harness~step 10 (a test step) needs a numeric `timeout-minutes` of 1 to 25
    the harness step before the Unit gate~sub~      - name: Unit\n        timeout-minutes: 10\n        run: >-\n          .tools/dotnet-coverage connect unit\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj -c Release --no-build\n          --logger "trx;LogFileName=unit.trx" --logger "console;verbosity=detailed"\n          --results-directory TestResults\n          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit.trx tests/unit-allowlist.txt\n          --require-postgres tests/unit-witness.txt\n      - name: Harness\n        timeout-minutes: 10\n        run: >-\n          .tools/dotnet-coverage connect unit\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj -c Release --no-build\n          --logger "trx;LogFileName=unit-roslyn14.trx" --logger "console;verbosity=detailed"\n          --results-directory TestResults\n          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx tests/unit-roslyn14-allowlist.txt\n          --require-postgres tests/unit-roslyn14-witness.txt\n~      - name: Harness\n        timeout-minutes: 10\n        run: >-\n          .tools/dotnet-coverage connect unit\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj -c Release --no-build\n          --logger "trx;LogFileName=unit-roslyn14.trx" --logger "console;verbosity=detailed"\n          --results-directory TestResults\n          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx tests/unit-roslyn14-allowlist.txt\n          --require-postgres tests/unit-roslyn14-witness.txt\n      - name: Unit\n        timeout-minutes: 10\n        run: >-\n          .tools/dotnet-coverage connect unit\n          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj -c Release --no-build\n          --logger "trx;LogFileName=unit.trx" --logger "console;verbosity=detailed"\n          --results-directory TestResults\n          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit.trx tests/unit-allowlist.txt\n          --require-postgres tests/unit-witness.txt\n~the harness step must come after the skip gate step of the Unit tier
    no Unit gate at all~sub~          dotnet run scripts/SkipGate.cs -- check TestResults/unit.trx tests/unit-allowlist.txt\n~          dotnet run scripts/SkipGate.cs -- check TestResults/unit-x.trx tests/unit-allowlist.txt\n~the harness step must come after the skip gate step of the Unit tier
    the crash blame flag off the harness step only~sub~--results-directory TestResults\n          --blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx~--results-directory TestResults\n          --blame-hang-timeout 5m\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx~the harness step lacks `--blame-crash`
    the hang timeout off the harness step only~sub~--blame-crash --blame-crash-dump-type mini --blame-hang-timeout 5m --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx~--blame-crash --blame-crash-dump-type mini --blame-hang-dump-type mini\n          -- xUnit.MaxParallelThreads=1\n      - run: >-\n          dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx~the harness step lacks `--blame-hang-timeout`
    no unit shutdown on failure~drop~./.tools/dotnet-coverage shutdown unit~~end the unit session on failure too
    the unit failure shutdown after a finished one~sub~steps.unit-shutdown.outcome != 'success'~steps.unit-shutdown.outcome == 'success'~end the unit session on failure too
    the unit failure shutdown that a cancel skips~sub~(failure() || cancelled()) && steps.unit-session~failure() && steps.unit-session~end the unit session on failure too
    the unit failure shutdown that a cancelled start skips~sub~steps.unit-session.outcome != 'skipped'~steps.unit-session.outcome == 'success'~end the unit session on failure too
    the unit session without its id~drop~id: unit-session~~needs `id: unit-session`
    the unit shutdown without its id~drop~id: unit-shutdown~~needs `id: unit-shutdown`
    no integration shutdown on failure~drop~./.tools/dotnet-coverage shutdown integration~~end the integration session on failure too
    the integration failure shutdown after a finished one~sub~steps.integration-shutdown.outcome != 'success'~steps.integration-shutdown.outcome == 'success'~end the integration session on failure too
    the integration failure shutdown that a cancel skips~sub~(failure() || cancelled()) && steps.integration-session~failure() && steps.integration-session~end the integration session on failure too
    the integration failure shutdown that a cancelled start skips~sub~steps.integration-session.outcome != 'skipped'~steps.integration-session.outcome == 'success'~end the integration session on failure too
    the integration session without its id~drop~id: integration-session~~needs `id: integration-session`
    the integration shutdown without its id~drop~id: integration-shutdown~~needs `id: integration-shutdown`
    sqlite output check removed~cut~- name: OutputSqlite~  demo-postgres:~demo-sqlite must have exactly one
    postgres check gone~sub~OutputPostgres\n        run: ~OutputPostgres\n        run: echo ~demo-postgres must have
    a masked output check~sub~-- output demo.log~-- output demo.log || true~demo-sqlite must have exactly one
    an if on the SQLite output check~ins~- name: OutputSqlite~        if: always()~demo-sqlite: the output check
    an if on the PostgreSQL output check~ins~- name: OutputPostgres~        if: always()~demo-postgres: the output check
    no SQLite demo job~sub~  demo-sqlite:~  demo-lite:~job demo-sqlite has no steps
    """.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('~'))
        .Select(p => (p[0].Trim(), p[1], p[2].Replace("\\n", "\n").Replace("{T}", "~"),
            p[3].Replace("\\n", "\n").Replace("{T}", "~"), p[4])).ToList();
