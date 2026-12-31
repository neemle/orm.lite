#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
// Stage guard for .github/workflows/ci.yml. The pipeline is four ordered stages, so that a broken gate or build stops
// the run before the expensive work: 1 static (every guard and self-test that needs no server, a strict build, then
// the dependency audit, which needs the restore of that build; the build is therefore not the last step of the stage),
// 2 test (the .NET 10 and .NET 11 legs), 3 package (pack, the consumer matrix and the guards that need the packages,
// and the NativeAOT smoke legs) and 4 demo (the demo on SQLite and on PostgreSQL). Facts a green build must not lose:
// the file holds exactly the jobs of those stages and no other; each job is named by its stage (`1 static`,
// `2 test (.NET ...)`, ...), which is how the run view reads; each job has exactly the `needs:` line of its stage (none
// for stage 1, so a job with no needs or one moved to another stage is refused); each job still runs the steps its
// stage owns, in order and with no `if:` (a gate that can be skipped gates nothing) ; no job has a job-level `if:`
// (it could skip a whole stage); `continue-on-error` is nowhere in the file; every upload-artifact step names a
// `retention-days:` of 1 to 14. The matrix legs and the roll-forward variables are scripts/MatrixShape.cs, the steps
// of the test job are scripts/WorkflowShape.cs and scripts/StepShape.cs.
//   dotnet run scripts/StageShape.cs -- check [<ci.yml>]    exit 0 pass, 1 shape failure, 2 usage
//   dotnet run scripts/StageShape.cs -- self-test           no workflow needed; every assertion has a negative case
// The reader knows the indentation ci.yml uses (job at 2, keys at 4, steps at 6, step keys at 8) and fails closed on
// anything else: a step is matched by the commands of its `run:` value (a `|` block is one command per line, a folded
// `>` block is one command), a command is the token or starts with the token and a space. In the static stage a step
// that runs a required token must not mask its exit code (`||`, `|`, `;`, `&` in its command), which is how a guard
// such as the dependency audit (ORML-414) would be turned into a step that never fails, and it must be exactly that one
// command (no argument that narrows it, no other command in its run block, no `shell:` key that replaces the shell).
// The test steps and their gates are read from ONE table, GateTable(): a row per test project step (Id, Job, Project,
// Trx, AllowList, Witness; the main step, the zone rerun of it, the ports project, the Unit tier and the three parts of
// the Integration tier), and one rule set holds for every row (ORML-296). R1 exactly one step of the row's job writes
// the row's TRX (one command, no `shell:`, no `if:` but success()); R2 that step runs the row's project; R3 exactly
// one step is the gate `dotnet run scripts/SkipGate.cs -- check TestResults/<Trx> <AllowList> --require-postgres
// <Witness>` as a WHOLE command (so a gate that reads another list, drops the witness or has a tail argument is not
// the gate), after its test step and before the next row's; R4 every `dotnet test` step and every SkipGate check
// command of ci.yml belongs to a row; R5 the table is sound (rows, unique Id, Trx and lists, a job of a stage); R6, in
// `check` only, the table agrees with the disk: every row's files exist, every test project (the tier folders and
// the legacy set that scripts/TierRootGuard.cs owns) and every tests/*-allowlist.txt and *-witness.txt is some row's.
// A new test project is a row here, not a new rule; WorkflowShape.cs and StepShape.cs read nothing from this table.
using Case = (string Name, string Op, string A, string B, string Expect);
using Stage = (string Job, string Name, string Needs, string[] Tokens);
using Gate = (string Id, string Job, string Project, string Trx, string AllowList, string Witness);

const string OutputCheck = "dotnet run scripts/CapabilityCheck.cs -- output demo.log";

if (args.Length == 1 && args[0] == "self-test") return SelfTest();
if (args.Length is 1 or 2 && args[0] == "check") return Check(args.Length == 2 ? args[1] : ".github/workflows/ci.yml");
Console.Error.WriteLine("usage: StageShape.cs check [<ci.yml>] | self-test");
return 2;

int Check(string path)
{
    if (!File.Exists(path))
    {
        Console.Error.WriteLine("FAIL: the file " + path + " does not exist");
        return 1;
    }
    var fails = Judge(File.ReadAllText(path), GateTable());
    fails.AddRange(JudgeDisk(Directory.GetCurrentDirectory(), GateTable()));
    foreach (var message in fails) Console.Error.WriteLine("FAIL: " + message);
    if (fails.Count == 0)
        Console.WriteLine("PASS: the jobs keep their stages, their needs and steps; each test step has its gate.");
    return fails.Count == 0 ? 0 : 1;
}

// the stages in order; a Needs of "" means the job has no needs line; the tokens are in the order of the job
Stage[] Stages() =>
[
    ("static", "1 static", "", StaticTokens()),
    ("test", "2 test (.NET ${{ matrix.dotnet }})", "static", TestTokens()),
    ("package", "3 package", "test", PackageTokens()),
    ("aot-smoke", "3 aot-smoke (.NET ${{ matrix.dotnet }})", "test", new[] { "dotnet publish tests/AotSmoke" }),
    ("demo-sqlite", "4 demo-sqlite", "package", new[] { "grep -qx 'demo ok'", OutputCheck }),
    ("demo-postgres", "4 demo-postgres", "package",
        new[] { "docker compose -f demo/compose.yaml up -d --wait", "grep -qx 'demo ok'", OutputCheck }),
];

string[] TestTokens() =>
[
    "dotnet build",
    ".tools/dotnet-coverage collect --server-mode --background --session-id unit",
    ".tools/dotnet-coverage connect unit",
    "dotnet run scripts/SkipGate.cs -- check",
    ".tools/dotnet-coverage connect unit 'dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj",
    "dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx",
    ".tools/dotnet-coverage shutdown unit",
    "dotnet run scripts/CoverageGate.cs -- check TestResults/unit.cobertura.xml --tier unit --mode report",
    "dotnet test",
    ".tools/dotnet-coverage collect --server-mode --background --session-id integration",
    ".tools/dotnet-coverage connect integration",
    .. new[] { "consumer", "postgres", "rest" }
        .Select(p => $"dotnet run scripts/SkipGate.cs -- check TestResults/integration-{p}.trx"),
    ".tools/dotnet-coverage shutdown integration",
    "dotnet run scripts/CoverageGate.cs -- check TestResults/integration.cobertura.xml --tier integration --mode report",
];

string[] StaticTokens() =>
[
    "dotnet run scripts/SkipGate.cs -- self-test",
    "dotnet run scripts/WorkflowShape.cs -- self-test", "dotnet run scripts/WorkflowShape.cs -- check",
    "dotnet run scripts/StepShape.cs -- self-test", "dotnet run scripts/StepShape.cs -- check",
    "dotnet run scripts/MatrixShape.cs -- self-test", "dotnet run scripts/MatrixShape.cs -- check",
    "dotnet run scripts/ComposeCoherence.cs -- self-test", "dotnet run scripts/ComposeCoherence.cs -- check",
    "dotnet run scripts/StageShape.cs -- self-test", "dotnet run scripts/StageShape.cs -- check",
    "dotnet run scripts/RetentionShape.cs -- self-test", "dotnet run scripts/RetentionShape.cs -- check",
    "dotnet run scripts/RunRetention.cs -- self-test",
    "dotnet run scripts/TierRootGuard.cs -- self-test", "dotnet run scripts/TierRootGuard.cs -- check",
    "dotnet run scripts/AppendOnlyLists.cs -- self-test", "dotnet run scripts/AppendOnlyLists.cs -- check",
    "dotnet run scripts/CoverageGate.cs -- self-test",
    "dotnet run scripts/DependencyAudit.cs -- self-test",
    "dotnet run scripts/TierOverlap.cs -- self-test",
    "dotnet run scripts/CapabilityCheck.cs -- self-test", "dotnet run scripts/CapabilityCheck.cs -- source",
    "dotnet build Neemle.OrmLite.slnx -c Release -warnaserror",
    "dotnet run scripts/TierOverlap.cs -- check",
    "dotnet run scripts/DependencyAudit.cs -- check",
];

string[] PackageTokens() =>
[
    "dotnet pack Neemle.OrmLite.slnx",
    "dotnet run scripts/ReadmeCheck.cs -- self-test", "dotnet run scripts/ReadmeCheck.cs -- source",
    "dotnet run scripts/PackVersions.cs -- self-test", "dotnet run scripts/PackCheck.cs -- package artifacts",
    "dotnet run scripts/PackCheck.cs -- demo-guard-self-test", "dotnet run scripts/PackCheck.cs -- demo-guard",
];

List<string> Judge(string text, Gate[] table)
{
    var f = new List<string>();
    var lines = Lines(text);
    var stages = Stages();
    var ids = Below(lines, "jobs:").Where(l => Indent(l) == 2).Select(l => l.Trim().TrimEnd(':')).ToList();
    foreach (var id in ids.Where(id => !stages.Any(s => s.Job == id)))
        f.Add("job `" + id + "` belongs to no stage (the stages are 1 static, 2 test, 3 package, 4 demo)");
    foreach (var stage in stages) JudgeStage(lines, stage, f);
    SessionBeforeServers(lines, f);
    foreach (var l in lines.Where(l => l.Contains("continue-on-error", StringComparison.Ordinal)))
        f.Add("continue-on-error is not allowed: " + l.Trim());
    JudgeTable(table, f);
    JudgeGates(lines, table, ids, f);
    return f;
}

// ---- reading: the lines of the file without blanks and comments, and the region below a header ----

int Indent(string line) => line.Length - line.TrimStart(' ').Length;

List<string> Lines(string text) => text.Split('\n').Select(l => l.TrimEnd('\r'))
    .Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')).ToList();

List<string> Below(List<string> lines, string header)
{
    var start = lines.FindIndex(l => l == header);
    var body = new List<string>();
    if (start < 0) return body;
    foreach (var l in lines.Skip(start + 1))
    {
        if (Indent(l) <= Indent(header)) break;
        body.Add(l);
    }
    return body;
}

// each step as its lines, the "- " of the first one replaced by two spaces so that every step key is at column 8
List<List<string>> StepsOf(List<string> job)
{
    var steps = new List<List<string>>();
    foreach (var l in Below(job, "    steps:"))
    {
        var dash = l.StartsWith("      - ", StringComparison.Ordinal);
        if (dash) steps.Add([]);
        if (steps.Count > 0) steps[^1].Add(dash ? "        " + l[8..] : l);
    }
    return steps;
}

List<string> Commands(List<string> step)
{
    var at = step.FindIndex(l => l.StartsWith("        run:", StringComparison.Ordinal));
    if (at < 0) return [];
    var value = step[at].Trim()[4..].Trim();
    var body = step.Skip(at + 1).TakeWhile(l => Indent(l) > 8).Select(l => l.Trim()).ToList();
    if (value.Length == 0 || value[0] == '|') return body;
    if (value[0] == '>') return [string.Join(" ", body)];
    return [value];
}

int Find(List<List<string>> steps, string token) => steps.FindIndex(s => Commands(s)
    .Any(c => c == token || c.StartsWith(token + " ", StringComparison.Ordinal)));

// ---- assertions on one job ----

void JudgeStage(List<string> lines, Stage stage, List<string> f)
{
    var job = Below(lines, "  " + stage.Job + ":");
    if (job.Count == 0)
    {
        f.Add("there is no job `" + stage.Job + "`");
        return;
    }
    var keys = job.Where(l => Indent(l) == 4).Select(l => l.Trim()).ToList();
    if (!keys.Contains("name: " + stage.Name))
        f.Add("job " + stage.Job + " lacks the line `name: " + stage.Name + "` (its stage, as the run view shows it)");
    var needs = keys.Where(k => k.StartsWith("needs:", StringComparison.Ordinal)).ToList();
    var want = stage.Needs.Length == 0 ? "no needs line" : "`needs: " + stage.Needs + "`";
    if (!needs.SequenceEqual(stage.Needs.Length == 0 ? new string[0] : new[] { "needs: " + stage.Needs }))
        f.Add("job " + stage.Job + " must have exactly the needs line " + want + ", it has: " + Join(needs));
    if (keys.Any(k => k.StartsWith("if:", StringComparison.Ordinal)))
        f.Add("job " + stage.Job + " has a job-level `if:`, which could skip its whole stage");
    Required(StepsOf(job), stage, f);
}

void Required(List<List<string>> steps, Stage stage, List<string> f)
{
    var at = stage.Tokens.Select(t => Find(steps, t)).ToArray();
    for (var k = 0; k < at.Length; k++)
        if (at[k] < 0) f.Add("job " + stage.Job + " has no step running `" + stage.Tokens[k] + "`");
        else if (k > 0 && at[k - 1] >= at[k])
            f.Add($"job {stage.Job}: the step `{stage.Tokens[k]}` must come after `{stage.Tokens[k - 1]}`");
    var held = Enumerable.Range(0, at.Length)
        .Where(k => at[k] >= 0 && (stage.Job == "static" || stage.Tokens[k] == OutputCheck)).ToList();
    foreach (var k in held)
        foreach (var c in Commands(steps[at[k]]).Where(c => Masks(c, stage.Tokens[k])))
            f.Add($"job {stage.Job}: the command `{c}` masks the exit code of `{stage.Tokens[k]}`");
    foreach (var k in held)
        if (Commands(steps[at[k]]) is var commands && (commands.Count != 1 || commands[0] != stage.Tokens[k]))
            f.Add($"job {stage.Job}: the step for `{stage.Tokens[k]}` must run exactly that command, found: "
                + Join(commands));
    foreach (var k in held.Where(k => steps[at[k]].Any(l => l.StartsWith("        shell:", StringComparison.Ordinal))))
        f.Add($"job {stage.Job}: a step that runs a required token has a `shell:` key, which can replace the "
            + "shell that runs it");
    foreach (var s in at.Where(s => s >= 0))
        if (steps[s].FirstOrDefault(l => l.StartsWith("        if:", StringComparison.Ordinal)) is { } c
            && c.Trim() != "if: success()")
            f.Add("job " + stage.Job + ": a step has `" + c.Trim() + "`, a gate that can be skipped");
    Uploads(steps, stage.Job, f);
}

bool Masks(string command, string token) =>
    (command == token || command.StartsWith(token + " ", StringComparison.Ordinal))
    && command[token.Length..].IndexOfAny(['|', ';', '&']) >= 0;

void Uploads(List<List<string>> steps, string job, List<string> f)
{
    foreach (var s in steps.Where(s => s.Any(l => l.Contains("uses: actions/upload-artifact@"))))
    {
        var days = s.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("retention-days: "));
        if (days is null || !int.TryParse(days[16..], out var n) || n is < 1 or > 14)
            f.Add("job " + job + ": an upload-artifact step needs a `retention-days:` of 1 to 14");
    }
}

// ---- the gate table: the required set of test steps and gates (ORML-296), one table and one rule set ----

// One row per test project step, in the order of ci.yml. Job is the job of ci.yml that holds the step and its gate.
// The list files are named here and nowhere else in scripts/; the rows of ORML-321 (the tests move to tier jobs) and
// ORML-322 (the ports project becomes a Unit one) are edits of this table, never a deletion of a row.
Gate[] GateTable() =>
[
    ("unit-ports", "test", "tests/Unit/Neemle.OrmLite.Tests.Unit.Ports/Neemle.OrmLite.Tests.Unit.Ports.csproj",
        "unit-ports.trx", "tests/unit-ports-allowlist.txt", "tests/unit-ports-witness.txt"),
    ("unit", "test", "tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj", "unit.trx",
        "tests/unit-allowlist.txt", "tests/unit-witness.txt"),
    ("unit-roslyn14", "test",
        "tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj",
        "unit-roslyn14.trx", "tests/unit-roslyn14-allowlist.txt", "tests/unit-roslyn14-witness.txt"),
    ("unit-zone", "test", "tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj", "unit-zone.trx",
        "tests/unit-zone-allowlist.txt", "tests/unit-zone-witness.txt"),
    ("main", "test", "tests/Tests/Tests.csproj", "tests.trx", "tests/skip-allowlist.txt", "tests/skip-witness.txt"),
    ("zone", "test", "tests/Tests/Tests.csproj", "zone.trx", "tests/zone-allowlist.txt", "tests/zone-witness.txt"),
    ("integration-consumer", "test",
        "tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj",
        "integration-consumer.trx", "tests/integration-consumer-allowlist.txt",
        "tests/integration-consumer-witness.txt"),
    ("integration-postgres", "test",
        "tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj",
        "integration-postgres.trx", "tests/integration-postgres-allowlist.txt",
        "tests/integration-postgres-witness.txt"),
    ("integration-rest", "test",
        "tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj",
        "integration-rest.trx", "tests/integration-rest-allowlist.txt", "tests/integration-rest-witness.txt"),
    ("integration-zone", "test",
        "tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj",
        "integration-zone.trx", "tests/integration-zone-allowlist.txt", "tests/integration-zone-witness.txt"),
];

// the gate of a row as one command: whole-command equality, so no argument can be added, dropped or swapped
string GateCommand(Gate g) =>
    $"dotnet run scripts/SkipGate.cs -- check TestResults/{g.Trx} {g.AllowList} --require-postgres {g.Witness}";

// `LogFileName=<trx>` followed by a quote, a space or the end of the command (so unit.trx is not integration-unit.trx)
bool Writes(string command, string trx)
{
    var key = "LogFileName=" + trx;
    for (var i = command.IndexOf(key, StringComparison.Ordinal); i >= 0;
         i = command.IndexOf(key, i + 1, StringComparison.Ordinal))
    {
        var end = i + key.Length;
        if (end == command.Length || command[end] is '"' or '\'' or ' ') return true;
    }
    return false;
}

// R5: the table itself
void JudgeTable(Gate[] table, List<string> f)
{
    if (table.Length == 0)
    {
        f.Add("gate table: the table has no row, so no test step is required");
        return;
    }
    var columns = new (string Name, Func<Gate, string> Get)[]
    {
        ("Id", g => g.Id), ("Project", g => g.Project), ("Trx", g => g.Trx),
        ("AllowList", g => g.AllowList), ("Witness", g => g.Witness),
    };
    foreach (var (name, get) in columns)
        foreach (var group in table.GroupBy(get).Where(g => g.Key.Length == 0 || (name != "Project" && g.Count() > 1)))
            f.Add(group.Key.Length == 0 ? $"gate table: a row has an empty {name}"
                : $"gate table: the {name} `{group.Key}` is used by {group.Count()} rows, it must be unique");
    foreach (var g in table.Where(g => !Stages().Any(s => s.Job == g.Job)))
        f.Add($"gate table: row {g.Id} names the job `{g.Job}`, which is no stage job");
}

// R1 to R4 over the rows and over every job of the file
void JudgeGates(List<string> lines, Gate[] table, List<string> jobs, List<string> f)
{
    var at = table.Select(g => JudgeRow(lines, g, f)).ToArray();
    for (var k = 0; k < table.Length; k++)
    {
        var g = table[k];
        if (at[k].Test >= 0 && at[k].Gate >= 0 && at[k].Gate < at[k].Test)
            f.Add($"job {g.Job}: the gate of row {g.Id} must come after the step that writes {g.Trx}");
        var next = Array.FindIndex(table, k + 1, r => r.Job == g.Job);
        if (next >= 0 && at[k].Gate >= 0 && at[next].Test >= 0 && at[k].Gate > at[next].Test)
            f.Add($"job {g.Job}: the gate of row {g.Id} must come before the step that writes {table[next].Trx}"
                + $" (row {table[next].Id})");
    }
    foreach (var job in jobs)
        foreach (var step in StepsOf(Below(lines, "  " + job + ":")))
        {
            var commands = Commands(step);
            if (commands.Any(c => c.Contains("dotnet test", StringComparison.Ordinal))
                && !table.Any(g => g.Job == job && commands.Any(c => Writes(c, g.Trx))))
                f.Add($"job {job}: a step runs `dotnet test` and writes the TRX of no row of GateTable(): "
                    + Join(commands));
            foreach (var c in commands.Where(c => c.Contains("SkipGate.cs -- check", StringComparison.Ordinal)
                         && !table.Any(g => g.Job == job && c == GateCommand(g))))
                f.Add($"job {job}: the command `{c}` runs a skip gate and is the gate of no row of GateTable()");
        }
}

// R1 to R3 for one row; the indexes of its test step and its gate step in the job, -1 where there is not exactly one
(int Test, int Gate) JudgeRow(List<string> lines, Gate g, List<string> f)
{
    var job = Below(lines, "  " + g.Job + ":");
    if (job.Count == 0)
    {
        f.Add($"row {g.Id}: there is no job `{g.Job}`");
        return (-1, -1);
    }
    var steps = StepsOf(job);
    var tests = Enumerable.Range(0, steps.Count).Where(k => Commands(steps[k]).Any(c => Writes(c, g.Trx))).ToList();
    var gates = Enumerable.Range(0, steps.Count).Where(k => Commands(steps[k]).Contains(GateCommand(g))).ToList();
    var (test, gate) = (-1, -1);
    if (tests.Count == 0) f.Add($"job {g.Job}: no step writes {g.Trx} (row {g.Id})");
    else if (tests.Count > 1) f.Add($"job {g.Job}: {tests.Count} steps write {g.Trx}, exactly one must (row {g.Id})");
    else
    {
        test = tests[0];
        var what = $"job {g.Job}: the step that writes {g.Trx}";
        StepForm(steps[test], what, g.Id, f);
        if (!Commands(steps[test]).Any(c => c.Contains("dotnet test " + g.Project + " ", StringComparison.Ordinal)))
            f.Add($"{what} does not run `dotnet test {g.Project} ` (row {g.Id})");
    }
    if (gates.Count == 0) f.Add($"job {g.Job}: no step runs the gate of row {g.Id}: `{GateCommand(g)}`");
    else if (gates.Count > 1) f.Add($"job {g.Job}: {gates.Count} steps run the gate of row {g.Id}, exactly one must");
    else
    {
        gate = gates[0];
        StepForm(steps[gate], $"job {g.Job}: the gate step of row {g.Id}", g.Id, f);
    }
    if (g.Project.StartsWith("tests/Unit/", StringComparison.Ordinal)) BeforeServers(steps, (test, gate), g, f);
    return (test, gate);
}

void BeforeServers(List<List<string>> steps, (int Test, int Gate) at, Gate g, List<string> f)
{
    var up = steps.FindIndex(s => Commands(s).Any(StartsServers));
    if (up < 0)
        f.Add($"job {g.Job}: no step starts the servers with `docker compose`, so the Unit row {g.Id} has no place");
    else if (at.Test > up || at.Gate > up)
        f.Add($"job {g.Job}: the Unit row {g.Id} must run before `docker compose` starts a server");
}

void SessionBeforeServers(List<string> lines, List<string> f)
{
    var steps = StepsOf(Below(lines, "  test:"));
    var up = steps.FindIndex(s => Commands(s).Any(StartsServers));
    if (up >= 0 && Find(steps, ".tools/dotnet-coverage shutdown unit") > up)
        f.Add("job test: the coverage session of the Unit tier must end before `docker compose` starts a server");
}

bool StartsServers(string command) =>
    command.StartsWith("docker compose ", StringComparison.Ordinal)
    && command.Split(' ').Any(w => w is "up" or "start");

// the step is one command, has no `shell:` and no `if:` but success()
void StepForm(List<string> step, string what, string row, List<string> f)
{
    var commands = Commands(step);
    if (commands.Count != 1) f.Add($"{what} must run exactly one command, found: {Join(commands)} (row {row})");
    if (step.Any(l => l.StartsWith("        shell:", StringComparison.Ordinal)))
        f.Add($"{what} has a `shell:` key, which can replace the shell that runs it (row {row})");
    if (step.FirstOrDefault(l => l.StartsWith("        if:", StringComparison.Ordinal)) is { } c
        && c.Trim() != "if: success()")
        f.Add($"{what} has `{c.Trim()}`, a step that can be skipped (row {row})");
}

// R6: the table against the disk below startDir; no solution file above it FAILS, it never skips
List<string> JudgeDisk(string startDir, Gate[] table)
{
    var f = new List<string>();
    var root = "";
    for (var d = new DirectoryInfo(startDir); d is not null && root.Length == 0; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) root = d.FullName;
    if (root.Length == 0)
    {
        f.Add($"Neemle.OrmLite.slnx is not found above {startDir}, so the table cannot be read against the disk");
        return f;
    }
    foreach (var g in table)
        foreach (var file in new[] { g.Project, g.AllowList, g.Witness }
                     .Where(p => !File.Exists(Path.Combine(root, p))))
            f.Add($"row {g.Id}: the file {file} does not exist");
    var projects = new List<string>();
    foreach (var tier in new[] { "tests/Unit", "tests/Integration" })
        if (Directory.Exists(Path.Combine(root, tier)))
            projects.AddRange(Directory
                .EnumerateFiles(Path.Combine(root, tier), "*.csproj", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/'))
                .Where(p => !p.Split('/').Any(x => x is "bin" or "obj")));
    try
    {
        var targets = System.Xml.Linq.XDocument.Load(Path.Combine(root, "build", "TestTierGuard.targets"));
        var value = targets.Descendants("OrmLiteLegacyTestProjects").Select(e => e.Value).SingleOrDefault();
        if (value is null) f.Add("build/TestTierGuard.targets holds no OrmLiteLegacyTestProjects property");
        else
            projects.AddRange(value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => p + "/" + p.Split('/')[^1] + ".csproj"));
    }
    catch (Exception e) when (e is IOException or System.Xml.XmlException or InvalidOperationException)
    {
        f.Add("build/TestTierGuard.targets cannot be read: " + e.Message);
    }
    foreach (var p in projects.Distinct().Where(p => table.All(g => g.Project != p)).Order(StringComparer.Ordinal))
        f.Add($"the test project {p} is the Project of no row of GateTable(): add a row, its steps and its lists");
    var tests = Path.Combine(root, "tests");
    var lists = Directory.Exists(tests)
        ? Directory.EnumerateFiles(tests, "*.txt", SearchOption.TopDirectoryOnly).Select(Path.GetFileName)
            .Where(n => n!.EndsWith("-witness.txt", StringComparison.Ordinal)
                || n.EndsWith("-allowlist.txt", StringComparison.Ordinal))
            .Select(n => "tests/" + n).Order(StringComparer.Ordinal).ToList()
        : [];
    if (lists.Count == 0) f.Add("no tests/*-witness.txt or tests/*-allowlist.txt file found on the disk");
    foreach (var l in lists.Where(l => table.All(g => g.AllowList != l && g.Witness != l)))
        f.Add($"the list file {l} is the AllowList or Witness of no row of GateTable()");
    return f;
}

// ---- self-test: a passing fixture, and one mutated negative per assertion ----

string Good() => """
name: ci
jobs:
  static:
    name: 1 static
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
      - run: dotnet run scripts/SkipGate.cs -- self-test
      - run: dotnet run scripts/WorkflowShape.cs -- self-test
      - run: dotnet run scripts/WorkflowShape.cs -- check
      - run: dotnet run scripts/StepShape.cs -- self-test
      - run: dotnet run scripts/StepShape.cs -- check
      - run: dotnet run scripts/MatrixShape.cs -- self-test
      - run: dotnet run scripts/MatrixShape.cs -- check
      - run: dotnet run scripts/ComposeCoherence.cs -- self-test
      - run: dotnet run scripts/ComposeCoherence.cs -- check
      - run: dotnet run scripts/StageShape.cs -- self-test
      - run: dotnet run scripts/StageShape.cs -- check
      - run: dotnet run scripts/RetentionShape.cs -- self-test
      - run: dotnet run scripts/RetentionShape.cs -- check
      - run: dotnet run scripts/RunRetention.cs -- self-test
      - run: dotnet run scripts/TierRootGuard.cs -- self-test
      - run: dotnet run scripts/TierRootGuard.cs -- check
      - run: dotnet run scripts/AppendOnlyLists.cs -- self-test
      - run: dotnet run scripts/AppendOnlyLists.cs -- check
      - run: dotnet run scripts/CoverageGate.cs -- self-test
      - run: dotnet run scripts/DependencyAudit.cs -- self-test
      - run: dotnet run scripts/TierOverlap.cs -- self-test
      - run: dotnet run scripts/CapabilityCheck.cs -- self-test
      - run: dotnet run scripts/CapabilityCheck.cs -- source
      - run: dotnet build Neemle.OrmLite.slnx -c Release -warnaserror
      - run: dotnet run scripts/TierOverlap.cs -- check
      - run: dotnet run scripts/DependencyAudit.cs -- check
  test:
    name: 2 test (.NET ${{ matrix.dotnet }})
    needs: static
    runs-on: ubuntu-latest
    steps:
      - run: dotnet build Neemle.OrmLite.slnx -c Release
      - run: .tools/dotnet-coverage collect --server-mode --background --session-id unit
      - name: Run ports
        run: >-
          .tools/dotnet-coverage connect unit
          'dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Ports/Neemle.OrmLite.Tests.Unit.Ports.csproj -c Release
          --no-build
          --logger "trx;LogFileName=unit-ports.trx" --results-directory TestResults'
      - name: Gate ports
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/unit-ports.trx tests/unit-ports-allowlist.txt
          --require-postgres tests/unit-ports-witness.txt
      - name: Run unit
        run: >-
          .tools/dotnet-coverage connect unit
          'dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj -c Release --no-build
          --logger "trx;LogFileName=unit.trx" --results-directory TestResults'
      - name: Gate unit
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/unit.trx tests/unit-allowlist.txt
          --require-postgres tests/unit-witness.txt
      - run: .tools/dotnet-coverage connect unit 'dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj -c Release --no-build --logger "trx;LogFileName=unit-roslyn14.trx"'
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx tests/unit-roslyn14-allowlist.txt --require-postgres tests/unit-roslyn14-witness.txt
      - run: .tools/dotnet-coverage shutdown unit
      - run: dotnet run scripts/CoverageGate.cs -- check TestResults/unit.cobertura.xml --tier unit --mode report
      - name: Run unit zone
        run: >-
          dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj -c Release --no-build
          --logger "trx;LogFileName=unit-zone.trx" --results-directory TestResults
      - name: Gate unit zone
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/unit-zone.trx tests/unit-zone-allowlist.txt
          --require-postgres tests/unit-zone-witness.txt
      - run: docker compose -f tests/compose.yaml up -d --wait --wait-timeout 120
      - name: Test
        run: >-
          dotnet test tests/Tests/Tests.csproj -c Release --no-build
          --logger "trx;LogFileName=tests.trx" --results-directory TestResults
          -- xUnit.MaxParallelThreads=1
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres tests/skip-witness.txt
      - name: Run zone
        run: >-
          dotnet test tests/Tests/Tests.csproj -c Release --no-build
          --logger "trx;LogFileName=zone.trx" --results-directory TestResults
      - name: Gate zone
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/zone.trx tests/zone-allowlist.txt
          --require-postgres tests/zone-witness.txt
      - run: .tools/dotnet-coverage collect --server-mode --background --session-id integration
      - run: .tools/dotnet-coverage connect integration 'dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj --logger "trx;LogFileName=integration-consumer.trx"'
      - name: Gate consumer
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/integration-consumer.trx
          tests/integration-consumer-allowlist.txt --require-postgres tests/integration-consumer-witness.txt
      - name: Run postgres
        run: >-
          .tools/dotnet-coverage connect integration
          'dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj
          --logger "trx;LogFileName=integration-postgres.trx"'
      - name: Gate postgres
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/integration-postgres.trx
          tests/integration-postgres-allowlist.txt --require-postgres tests/integration-postgres-witness.txt
      - name: Run rest
        run: >-
          .tools/dotnet-coverage connect integration
          'dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj
          --logger "trx;LogFileName=integration-rest.trx"'
      - name: Gate rest
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/integration-rest.trx
          tests/integration-rest-allowlist.txt --require-postgres tests/integration-rest-witness.txt
      - run: .tools/dotnet-coverage shutdown integration
      - run: dotnet run scripts/CoverageGate.cs -- check TestResults/integration.cobertura.xml --tier integration --mode report
      - name: Run integration zone
        run: >-
          dotnet test tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj
          --logger "trx;LogFileName=integration-zone.trx"
      - name: Gate integration zone
        run: >-
          dotnet run scripts/SkipGate.cs -- check TestResults/integration-zone.trx
          tests/integration-zone-allowlist.txt --require-postgres tests/integration-zone-witness.txt
      - name: Keep
        if: always()
        uses: actions/upload-artifact@v7
        with:
          name: test-results-${{ matrix.dotnet }}
          path: TestResults
          retention-days: 7
  package:
    name: 3 package
    needs: test
    runs-on: ubuntu-latest
    steps:
      - run: dotnet pack Neemle.OrmLite.slnx -c Release -o artifacts -m:1
      - run: dotnet run scripts/ReadmeCheck.cs -- self-test
      - run: dotnet run scripts/ReadmeCheck.cs -- source
      - run: dotnet run scripts/PackVersions.cs -- self-test
      - run: dotnet run scripts/PackCheck.cs -- package artifacts
      - run: dotnet run scripts/PackCheck.cs -- demo-guard-self-test
      - run: dotnet run scripts/PackCheck.cs -- demo-guard
  aot-smoke:
    name: 3 aot-smoke (.NET ${{ matrix.dotnet }})
    needs: test
    runs-on: ubuntu-latest
    steps:
      - run: dotnet publish tests/AotSmoke -c Release
  demo-sqlite:
    name: 4 demo-sqlite
    needs: package
    runs-on: ubuntu-latest
    steps:
      - run: |
          dotnet run --project demo -c Release | tee demo.log
          grep -qx 'demo ok' demo.log
      - run: dotnet run scripts/CapabilityCheck.cs -- output demo.log
  demo-postgres:
    name: 4 demo-postgres
    needs: package
    runs-on: ubuntu-latest
    steps:
      - run: docker compose -f demo/compose.yaml up -d --wait --wait-timeout 120
      - run: |
          dotnet run --project demo -c Release --no-build | tee demo.log
          grep -qx 'demo ok' demo.log
      - run: dotnet run scripts/CapabilityCheck.cs -- output demo.log
""";

string Join(IEnumerable<string> items) => string.Join(" | ", items);

string Apply(string text, Case c)
{
    var lines = text.Split('\n').ToList();
    var at = lines.FindIndex(l => l.Contains(c.A, StringComparison.Ordinal));
    if (c.Op == "sub") return text.Replace(c.A, c.B, StringComparison.Ordinal);
    if (at < 0) return text;
    if (c.Op == "drop") return string.Join('\n', lines.Where(l => !l.Contains(c.A, StringComparison.Ordinal)));
    if (c.Op is "dropstep" or "beforestep" or "afterstep") return MoveStep(lines, c, at);
    if (c.Op == "ins") lines.Insert(at + 1, c.B);
    if (c.Op != "before") return string.Join('\n', lines);
    var moved = lines[at];
    lines.RemoveAt(at);
    lines.Insert(lines.FindIndex(l => l.Contains(c.B, StringComparison.Ordinal)), moved);
    return string.Join('\n', lines);
}

// the whole step (from its `- ` line to the next step or key) that holds line `at`: removed (dropstep), moved before
// the step with the first line holding b (beforestep) or after it (afterstep)
string MoveStep(List<string> lines, Case c, int at)
{
    var start = at;
    while (!lines[start].StartsWith("      - ", StringComparison.Ordinal)) start--;
    var end = at + 1;
    while (end < lines.Count && lines[end].StartsWith("        ", StringComparison.Ordinal)) end++;
    var step = lines.GetRange(start, end - start);
    lines.RemoveRange(start, end - start);
    if (c.Op == "dropstep") return string.Join('\n', lines);
    var other = lines.FindIndex(l => l.Contains(c.B, StringComparison.Ordinal));
    if (other < 0) return string.Join('\n', lines.Concat(step));
    var first = other;
    while (!lines[first].StartsWith("      - ", StringComparison.Ordinal)) first--;
    var last = other + 1;
    while (last < lines.Count && lines[last].StartsWith("        ", StringComparison.Ordinal)) last++;
    lines.InsertRange(c.Op == "beforestep" ? first : last, step);
    return string.Join('\n', lines);
}

bool Holds(Case c)
{
    var mutated = Apply(Good(), c);
    var fails = Judge(mutated, GateTable());
    var ok = mutated != Good() && fails.Any(m => m.Contains(c.Expect, StringComparison.Ordinal));
    if (!ok)
        Console.Error.WriteLine($"SELF-TEST FAIL: {c.Name}: expected `{c.Expect}`, applied: {mutated != Good()}, got: "
            + (fails.Count == 0 ? "none" : string.Join(" | ", fails)));
    return ok;
}

int SelfTest()
{
    var good = Judge(Good(), GateTable());
    if (good.Count > 0) Console.Error.WriteLine("SELF-TEST FAIL: the fixture is refused: " + string.Join(" | ", good));
    var cases = Cases();
    var failed = cases.Count(c => !Holds(c)) + (good.Count > 0 ? 1 : 0);
    var (tables, tableFailed) = TableCases();
    var (disks, diskFailed) = DiskCases();
    failed += tableFailed + diskFailed;
    Console.WriteLine("self-test: 1 passing fixture and " + (cases.Count + tables + disks) + " mutated cases, "
        + failed + " failed");
    return failed == 0 ? 0 : 1;
}

// a case is name ~ operation ~ operand a ~ operand b ~ expected failure. The operations: sub (replace a by b, all
// occurrences), drop (remove the lines with a), ins (add the line b after the first line with a), before (move the
// first line with a before the first line with b) and, on whole steps, dropstep, beforestep and afterstep (the step
// with the first line with a is removed, moved before or moved after the step with the first line with b); \n in an
// operand is a line break. Besides the table, every step that a stage requires is removed once, so a gate step that
// nobody wrote a case for is still pinned. The gate rows (GateCaseTable) are written by hand with the file names typed
// in the row, as the fixture types them; the `breadth:` rows are generated from GateTable() for all seven rows and are
// breadth, not the oracle.
List<Case> Cases()
{
    var table = Parse(CaseTable());
    var removed = Stages().SelectMany(s => s.Tokens).Distinct()
        .Select(t => ("a removed step: " + t, "drop", t, "", "no step running `" + t + "`"));
    var rows = GateTable();
    var breadth = rows.SelectMany((g, k) => new Case[]
    {
        ($"breadth: the step of row {g.Id} removed", "dropstep", "LogFileName=" + g.Trx, "",
            $"no step writes {g.Trx} (row {g.Id})"),
        ($"breadth: the gate of row {g.Id} removed", "dropstep", $"check TestResults/{g.Trx}", "",
            $"no step runs the gate of row {g.Id}"),
        ($"breadth: the gate of row {g.Id} on the allow-list of the next row", "sub", g.AllowList,
            rows[(k + 1) % rows.Length].AllowList, $"no step runs the gate of row {g.Id}"),
    });
    return table.Concat(removed).Concat(Parse(GateCaseTable())).Concat(breadth).ToList();
}

// a line that starts with + continues the line before it (the + is dropped): a row may be wrapped within 120 columns
List<Case> Parse(string table)
{
    var rows = new List<string>();
    foreach (var l in table.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        if (l.StartsWith('+') && rows.Count > 0) rows[^1] += l[1..];
        else rows.Add(l);
    return rows.Select(l => l.Split('~'))
        .Select(p => (p[0].Trim(), p[1], p[2].Replace("\\n", "\n"), p[3].Replace("\\n", "\n"), p[4])).ToList();
}

// The rows `the audit check with a shell that never runs it`, `the audit check narrowed to one project` and `the audit
// check in a block that swallows its exit code` are reviewer tests placed unchanged (ORML-414, FULL, round 1 for the
// last two, round 2 for the first); a row cannot carry a comment, and may be longer than 120 characters.
string CaseTable() => """
    test without needs~drop~    needs: static~~job test must have exactly the needs line `needs: static`
    test needs another stage~sub~    needs: static~    needs: package~job test must have exactly the needs line
    package without needs~drop~    needs: test~~job package must have exactly the needs line
    package needs the static stage~sub~    needs: test~    needs: static~job package must have exactly
    demos moved up to the test stage~sub~    needs: package~    needs: test~job demo-sqlite must have exactly
    static with a needs line~ins~  static:~    needs: test~job static must have exactly the needs line no needs
    a list of needs~sub~    needs: static~    needs:\n      - static~job test must have exactly
    a job moved to the wrong stage~sub~name: 3 package~name: 2 package~job package lacks the line `name: 3 package`
    a leg named without its stage~sub~name: 2 test (.NET~name: test (.NET~job test lacks the line `name: 2 test
    an aot leg named as the test stage~sub~name: 3 aot-smoke~name: 2 aot-smoke~job aot-smoke lacks the line
    the static stage renamed~sub~name: 1 static~name: static~job static lacks the line `name: 1 static`
    an extra job~sub~  demo-sqlite:~  demo-extra:~belongs to no stage
    no demo job~sub~  demo-sqlite:~  demo-extra:~there is no job `demo-sqlite`
    no aot job~sub~  aot-smoke:~  aot:~there is no job `aot-smoke`
    no static job~sub~  static:~  fast:~there is no job `static`
    a job with an if~ins~  static:~    if: always()~job static has a job-level `if:`
    a step with an if~ins~SkipGate.cs -- self-test~        if: always()~a gate that can be skipped
    an if on the test gate~ins~SkipGate.cs -- check~        if: false~a gate that can be skipped
    continue-on-error on a job~ins~  static:~    continue-on-error: true~continue-on-error is not allowed
    continue-on-error on a step~ins~StageShape.cs -- check~        continue-on-error: true~continue-on-error is not
    continue-on-error on a demo~ins~  demo-postgres:~    continue-on-error: true~continue-on-error is not allowed
    the build before the guards~before~-warnaserror~SkipGate.cs -- self-test~must come after
    a check before its self-test~before~StepShape.cs -- check~StepShape.cs -- self-test~must come after
    the retention check first~before~RetentionShape.cs -- check~RetentionShape.cs -- self-test~must come after
    the audit check before the build~before~Audit.cs -- check~-warnaserror~Audit.cs -- check` must come after
    the build before the audit self-test~before~-warnaserror~Audit.cs -- self-test~-warnaserror` must come after
    the audit check before its test~before~Audit.cs -- check~Audit.cs -- self-test~must come after
    an if on the audit check~ins~Audit.cs -- check~        if: always()~a gate that can be skipped
    an if on the audit self-test~ins~Audit.cs -- self-test~        if: false~a gate that can be skipped
    the audit check masked by an or~sub~Audit.cs -- check~Audit.cs -- check || true~masks the exit code of
    the audit check piped~sub~Audit.cs -- check~Audit.cs -- check | tee a.log~masks the exit code
    the audit self-test masked~sub~Audit.cs -- self-test~Audit.cs -- self-test || true~masks the exit code
    continue-on-error on the audit~ins~Audit.cs -- check~        continue-on-error: true~continue-on-error is not
    the audit check with a shell that never runs it~ins~Audit.cs -- check~        shell: cat~has a `shell:` key
    the audit check narrowed to one project~sub~      - run: dotnet run scripts/DependencyAudit.cs -- check~      - run: dotnet run scripts/DependencyAudit.cs -- check src/Core/Core.csproj~must run exactly that command
    the audit check in a block that swallows its exit code~sub~      - run: dotnet run scripts/DependencyAudit.cs -- check~      - run: |\n          set +e\n          dotnet run scripts/DependencyAudit.cs -- check\n          true~must run exactly that command
    a build that is not strict~sub~ -c Release -warnaserror~ -c Release~Release -warnaserror`
    the capability check before its self-test~before~CapabilityCheck.cs -- source~CapabilityCheck.cs -- self-test~must come after
    an if on the capability check~ins~CapabilityCheck.cs -- source~        if: always()~a gate that can be skipped
    the capability check masked~sub~CapabilityCheck.cs -- source~CapabilityCheck.cs -- source || true~masks the exit code
    the ReadmeCheck source first~before~ReadmeCheck.cs -- source~ReadmeCheck.cs -- self-test~must come after
    the gate of the test job before the tests~before~check TestResults/tests.trx~- name: Test~must come after
    the harness step before the first gate~before~Roslyn14.csproj~- name: Gate ports~must come after
    the harness gate before the harness step~before~check TestResults/unit-roslyn14.trx~Roslyn14.csproj~must come after
    the harness step after the Integration tier~before~- run: .tools/dotnet-coverage connect integration~Roslyn14.csproj~must come after
    an if on the harness step~ins~Roslyn14.csproj~        if: false~a gate that can be skipped
    an if on the harness gate~ins~check TestResults/unit-roslyn14.trx~        if: false~a gate that can be skipped
    an always on the harness step~ins~Roslyn14.csproj~        if: always()~a gate that can be skipped
    the unit session ending after compose~afterstep~shutdown unit~compose.yaml up~Unit tier must end before
    the harness gate on the Unit lists~sub~check TestResults/unit-roslyn14.trx tests/unit-roslyn14-allowlist.txt~check TestResults/unit.trx tests/unit-allowlist.txt~no step running `dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx`
    no retention days~drop~retention-days: 7~~needs a `retention-days:` of 1 to 14
    retention days of ninety~sub~retention-days: 7~retention-days: 90~needs a `retention-days:` of 1 to 14
    retention days that is no number~sub~retention-days: 7~retention-days: soon~needs a `retention-days:` of 1 to 14
    the output check removed from the SQLite demo~sub~
    +      - run: dotnet run scripts/CapabilityCheck.cs -- output demo.log\n  demo-postgres:
    +~  demo-postgres:~job demo-sqlite has no step running `dotnet run scripts/CapabilityCheck.cs
    + -- output demo.log`
    the output check removed from the PostgreSQL demo~sub~
    +--no-build | tee demo.log\n          grep -qx 'demo ok' demo.log\n      - run: dotnet
    +~--no-build | tee demo.log\n          grep -qx 'demo ok' demo.log\n      - run: echo
    +~job demo-postgres has no step running `dotnet run scripts/CapabilityCheck.cs -- output demo.log`
    the output check before its demo run~beforestep~CapabilityCheck.cs -- output~grep -qx~must come after
    an if on the output check~ins~CapabilityCheck.cs -- output~        if: always()~a gate that can be skipped
    the output check masked~sub~-- output demo.log~-- output demo.log || true~masks the exit code of
    the output check with a shell that never runs it~ins~CapabilityCheck.cs -- output~        shell: cat
    +~has a `shell:` key
    the output check reading another log~sub~-- output demo.log~-- output other.log
    +~no step running `dotnet run scripts/CapabilityCheck.cs -- output demo.log`
    """;

// The gate rows of ORML-296 (R1 to R4), by hand. Every operand is typed as the fixture types it. The row `the unit gate
// in a block with a second command` is longer than 120 characters because its operand holds a whole gate line.
string GateCaseTable() => """
    the unit step removed~dropstep~LogFileName=unit.trx~~no step writes unit.trx (row unit)
    the unit gate removed~dropstep~check TestResults/unit.trx~~no step runs the gate of row unit
    the ports step removed~dropstep~LogFileName=unit-ports.trx~~no step writes unit-ports.trx (row unit-ports)
    the ports gate removed~dropstep~check TestResults/unit-ports.trx~~no step runs the gate of row unit-ports
    the zone step removed~dropstep~LogFileName=zone.trx~~no step writes zone.trx (row zone)
    the zone gate removed~dropstep~check TestResults/zone.trx~~no step runs the gate of row zone
    the unit gate on the ports allow-list~sub~tests/unit-allowlist.txt~tests/unit-ports-allowlist.txt~no step runs the gate
    + of row unit
    the unit gate on the ports witness~sub~tests/unit-witness.txt~tests/unit-ports-witness.txt~no step runs the gate of row
    + unit
    the unit gate checking ports.trx~sub~check TestResults/unit.trx~check TestResults/unit-ports.trx~no step runs the gate
    + of row unit
    the unit gate without the witness~sub~\n          --require-postgres tests/unit-witness.txt~~no step runs the gate
    + of row unit
    the unit gate with a tail argument~sub~tests/unit-witness.txt~tests/unit-witness.txt --no-such-flag~no step runs
    + the gate of row unit
    the ports gate without the witness~sub~\n          --require-postgres tests/unit-ports-witness.txt~~no step runs
    + the gate of row unit-ports
    the rest gate with the unit witness~sub~tests/integration-rest-witness.txt~tests/unit-witness.txt~gate of row
    + integration-rest
    the rest gate with the postgres
    + witness~sub~tests/integration-rest-witness.txt~tests/integration-postgres-witness.txt~gate of row integration-rest
    the main gate on the zone lists~sub~tests/skip-allowlist.txt --require-postgres
    + tests/skip-witness.txt~tests/zone-allowlist.txt --require-postgres tests/zone-witness.txt~no step runs the gate
    + of row main
    the zone gate on the main lists~sub~tests/zone-allowlist.txt\n          --require-postgres
    + tests/zone-witness.txt~tests/skip-allowlist.txt\n          --require-postgres tests/skip-witness.txt~no step
    + runs the gate of row zone
    the unit step running another project file~sub~tests/Unit/Neemle.OrmLite.Tests.Unit/~tests/Tests/~does not
    + run `dotnet test tests/Unit/
    two steps writing unit.trx~ins~--require-postgres tests/unit-witness.txt~      - run: echo LogFileName=unit.trx~2
    + steps write unit.trx
    the unit step in a block of two commands~sub~- name: Run unit\n        run: >-~- name: Run unit\n        run:
    + |~the step that writes unit.trx must run exactly one command
    the unit step with a shell key~ins~- name: Run unit~        shell: bash~the step that writes unit.trx has a
    + `shell:` key
    the unit step with an if~ins~- name: Run unit~        if: always()~the step that writes unit.trx has `if: always()`
    the unit gate with an if~ins~- name: Gate unit~        if: always()~the gate step of row unit has `if: always()`
    the unit gate with a shell key~ins~- name: Gate unit~        shell: bash~the gate step of row unit has a `shell:`
    + key
    the unit gate in a block with a second command~sub~      - name: Gate unit\n        run: >-\n          dotnet run
    + scripts/SkipGate.cs -- check TestResults/unit.trx tests/unit-allowlist.txt\n          --require-postgres
    + tests/unit-witness.txt~      - name: Gate unit\n        run: |\n          dotnet run scripts/SkipGate.cs --
    + check TestResults/unit.trx tests/unit-allowlist.txt --require-postgres tests/unit-witness.txt\n          echo
    + done~the gate step of row unit must run exactly one command
    a decoy of the unit gate before the gate~ins~--logger "trx;LogFileName=unit.trx" --results-directory
    + TestResults~      - run: echo "SkipGate.cs -- check TestResults/unit.trx tests/unit-allowlist.txt"~is the gate
    + of no row of GateTable()
    a decoy of the unit gate after the gate~ins~--require-postgres tests/unit-witness.txt~      - run: echo
    + "SkipGate.cs -- check TestResults/unit.trx tests/unit-allowlist.txt"~is the gate of no row of GateTable()
    the unit gate before the unit step~beforestep~check TestResults/unit.trx~- name: Run unit~the gate of row unit
    + must come after the step that writes unit.trx
    the ports step after the unit step~afterstep~LogFileName=unit-ports.trx~LogFileName=unit.trx~the gate of row
    + unit-ports must come after the step that writes unit-ports.trx
    the unit step before the ports gate~beforestep~LogFileName=unit.trx~check TestResults/unit-ports.trx~the gate of row
    + unit-ports must come before the step that writes unit.trx
    the ports step below the compose step~afterstep~LogFileName=unit-ports.trx~compose.yaml up~the Unit row unit-ports
    + must run before
    the ports gate below the compose step~afterstep~check TestResults/unit-ports.trx~compose.yaml up~the Unit row
    + unit-ports must run before
    the unit step below the compose step~afterstep~LogFileName=unit.trx~compose.yaml up~the Unit row unit must run before
    the unit gate below the compose step~afterstep~check TestResults/unit.trx~compose.yaml up~the Unit row unit must run
    + before
    the harness step below the compose step~afterstep~Roslyn14.csproj~compose.yaml up~the Unit row unit-roslyn14 must run
    + before
    the harness gate below the compose step~afterstep~check TestResults/unit-roslyn14.trx~compose.yaml up~the Unit row
    + unit-roslyn14 must run before
    the overlap check before the strict build~before~TierOverlap.cs -- check~-warnaserror~TierOverlap.cs -- check` must
    + come after
    the Unit zone step below the compose step~afterstep~LogFileName=unit-zone.trx~compose.yaml up~the Unit row unit-zone
    + must run before
    the compose step above the Unit tier~before~- run: docker compose -f tests~- name: Run ports~the Unit row unit-ports
    + must run before
    no compose step in the test job~drop~docker compose -f tests/compose.yaml up~~no step starts the servers
    a dotnet test step that writes no row's TRX~ins~--require-postgres tests/unit-witness.txt~      - run: dotnet test
    + tests/Unit/New.csproj --logger "trx;LogFileName=new.trx"~writes the TRX of no row of GateTable()
    a dotnet test step with a TRX of another job~ins~      - run: dotnet pack~      - run: dotnet test --logger
    + "trx;LogFileName=unit.trx"~job package: a step runs `dotnet test`
    a skip gate that is the gate of no row~ins~--require-postgres tests/unit-witness.txt~      - run: dotnet run
    + scripts/SkipGate.cs -- check TestResults/x.trx tests/x-allowlist.txt~is the gate of no row of GateTable()
    """;

// R5, by hand: tables that are judged without the file (JudgeTable) and, last, tables that are passed to Judge with
// the fixture, which is how `check` and the self-test hand the table in
(int Run, int Failed) TableCases()
{
    Gate A() => ("a", "test", "tests/A.csproj", "a.trx", "tests/a-allowlist.txt", "tests/a-witness.txt");
    Gate B() => ("b", "test", "tests/B.csproj", "b.trx", "tests/b-allowlist.txt", "tests/b-witness.txt");
    var cases = new (string Name, Gate[] Table, string Expect)[]
    {
        ("an empty table", [], "the table has no row"),
        ("a row on a job that is no stage", [A(), B() with { Job = "nope" }], "row b names the job `nope`"),
        ("a duplicate Id", [A(), B() with { Id = "a" }], "the Id `a` is used by 2 rows"),
        ("a duplicate Trx", [A(), B() with { Trx = "a.trx" }], "the Trx `a.trx` is used by 2 rows"),
        ("a duplicate allow-list", [A(), B() with { AllowList = A().AllowList }], "AllowList `tests/a-allowlist.txt`"),
        ("a duplicate witness", [A(), B() with { Witness = A().Witness }], "Witness `tests/a-witness.txt`"),
        ("an empty Trx", [A(), B() with { Trx = "" }], "a row has an empty Trx"),
        ("an empty witness", [A(), B() with { Witness = "" }], "a row has an empty Witness"),
    };
    var failed = 0;
    foreach (var c in cases)
    {
        var fails = new List<string>();
        JudgeTable(c.Table, fails);
        failed += Expect(c.Name, fails, c.Expect);
    }
    Gate extra = ("extra", "test", "tests/X.csproj", "x.trx", "tests/x-allowlist.txt", "tests/x-witness.txt");
    failed += Expect("a table row that ci.yml does not use", Judge(Good(), [.. GateTable(), extra]),
        "no step writes x.trx (row extra)");
    var nope = GateTable().Select(g => g.Id == "unit" ? g with { Job = "nope" } : g).ToArray();
    failed += Expect("a table row on a job that ci.yml lacks", Judge(Good(), nope), "row unit: there is no job `nope`");
    failed += Expect("a table row on a job that is no stage", Judge(Good(), nope), "row unit names the job `nope`");
    failed += Expect("an empty table through Judge", Judge(Good(), []), "the table has no row");
    return (cases.Length + 4, failed);
}

int Expect(string name, List<string> fails, string expect)
{
    var ok = expect.Length == 0 ? fails.Count == 0 : fails.Any(m => m.Contains(expect, StringComparison.Ordinal));
    if (!ok)
        Console.Error.WriteLine($"SELF-TEST FAIL: {name}: expected `{expect}`, got: "
            + (fails.Count == 0 ? "none" : string.Join(" | ", fails)));
    return ok ? 0 : 1;
}

// R6, by hand, on a scratch tree under the temp folder (never on the checkout): a good tree that passes, and the ways
// it stops agreeing with the table. Start is the folder below the tree root that `check` would start from.
(int Run, int Failed) DiskCases()
{
    string[] none = [];
    var cases = new (string Name, Action<string> Tweak, string Start, string Expect)[]
    {
        ("the good tree", r => { }, "", ""),
        ("the good tree, read from a folder below the root", r => { }, "tests/Unit/U", ""),
        ("a list in a sub folder of tests", r => Put(r, "tests/Sub/y-allowlist.txt"), "", ""),
        ("a project in bin or obj", r => Put(r, "tests/Unit/U/obj/Z.csproj"), "", ""),
        ("a Unit project that is no row", r => Put(r, "tests/Unit/V/V.csproj"),
            "", "the test project tests/Unit/V/V.csproj is the Project of no row"),
        ("an Integration project that is no row", r => Put(r, "tests/Integration/W/W.csproj"),
            "", "the test project tests/Integration/W/W.csproj is the Project of no row"),
        ("a legacy project that is no row",
            r => Put(r, "build/TestTierGuard.targets", Targets("tests/Tests;tests/Old")),
            "", "the test project tests/Old/Old.csproj is the Project of no row"),
        ("an allow-list that is no row's", r => Put(r, "tests/x-allowlist.txt"),
            "", "the list file tests/x-allowlist.txt is the AllowList or Witness of no row"),
        ("a witness list that is no row's", r => Put(r, "tests/x-witness.txt"),
            "", "the list file tests/x-witness.txt is the AllowList or Witness of no row"),
        ("a row whose list is missing", r => File.Delete(Path.Combine(r, "tests/a-witness.txt")),
            "", "row a: the file tests/a-witness.txt does not exist"),
        ("a row whose project is missing", r => File.Delete(Path.Combine(r, "tests/Unit/U/U.csproj")),
            "", "row a: the file tests/Unit/U/U.csproj does not exist"),
        ("a targets file without the property", r => Put(r, "build/TestTierGuard.targets", "<Project />"),
            "", "holds no OrmLiteLegacyTestProjects property"),
        ("no targets file", r => File.Delete(Path.Combine(r, "build/TestTierGuard.targets")),
            "", "build/TestTierGuard.targets cannot be read"),
        ("no solution file above the start", r => File.Delete(Path.Combine(r, "Neemle.OrmLite.slnx")),
            "", "Neemle.OrmLite.slnx is not found above"),
    };
    var failed = 0;
    foreach (var c in cases)
    {
        var root = Path.Combine(Path.GetTempPath(), "stageshape-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var file in TreeFiles()) Put(root, file);
            Put(root, "build/TestTierGuard.targets", Targets("tests/Tests"));
            c.Tweak(root);
            failed += Expect(c.Name, JudgeDisk(Path.Combine(root, c.Start), DiskTable()), c.Expect);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
    return (cases.Length, failed);
}

// the files of the good tree (the targets file is written beside them): the legacy and the tier projects, the lists of
// the four rows, a list that is not a top level one and a file that is no list
string[] TreeFiles() =>
[
    "Neemle.OrmLite.slnx", "tests/Tests/Tests.csproj", "tests/Unit/P/P.csproj",
    "tests/Unit/U/U.csproj", "tests/Integration/I/I.csproj", "tests/engine-apis.txt",
    "tests/Unit/Neemle.OrmLite.Tests.Unit/Ports/core-coupling-allowlist.txt",
    .. new[] { "a", "b", "c", "d" }.SelectMany(n => new[] { $"tests/{n}-allowlist.txt", $"tests/{n}-witness.txt" }),
];

Gate[] DiskTable() =>
[
    ("a", "test", "tests/Unit/U/U.csproj", "a.trx", "tests/a-allowlist.txt", "tests/a-witness.txt"),
    ("b", "test", "tests/Integration/I/I.csproj", "b.trx", "tests/b-allowlist.txt", "tests/b-witness.txt"),
    ("c", "test", "tests/Tests/Tests.csproj", "c.trx", "tests/c-allowlist.txt", "tests/c-witness.txt"),
    ("d", "test", "tests/Unit/P/P.csproj", "d.trx", "tests/d-allowlist.txt", "tests/d-witness.txt"),
];

string Targets(string value) =>
    "<Project><PropertyGroup><OrmLiteLegacyTestProjects>" + value
    + "</OrmLiteLegacyTestProjects></PropertyGroup></Project>";

void Put(string root, string relative, string text = "")
{
    var path = Path.Combine(root, relative);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, text);
}
