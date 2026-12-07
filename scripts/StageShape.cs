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
using Case = (string Name, string Op, string A, string B, string Expect);
using Stage = (string Job, string Name, string Needs, string[] Tokens);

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
    var fails = Judge(File.ReadAllText(path));
    foreach (var message in fails) Console.Error.WriteLine("FAIL: " + message);
    if (fails.Count == 0) Console.WriteLine("PASS: the jobs keep their stages, their needs and their steps.");
    return fails.Count == 0 ? 0 : 1;
}

// the stages in order; a Needs of "" means the job has no needs line; the tokens are in the order of the job
Stage[] Stages() =>
[
    ("static", "1 static", "", StaticTokens()),
    ("test", "2 test (.NET ${{ matrix.dotnet }})", "static", TestTokens()),
    ("package", "3 package", "test", PackageTokens()),
    ("aot-smoke", "3 aot-smoke (.NET ${{ matrix.dotnet }})", "test", new[] { "dotnet publish tests/AotSmoke" }),
    ("demo-sqlite", "4 demo-sqlite", "package", new[] { "grep -qx 'demo ok'" }),
    ("demo-postgres", "4 demo-postgres", "package",
        new[] { "docker compose -f demo/compose.yaml up -d --wait", "grep -qx 'demo ok'" }),
];

// the cascade of job test: the build, the main test step and its gate, the Roslyn 4.14 harness of the Unit tier and its
// gate (ORML-356: its own step, TRX and lists, since a compiler newer than the Unit project's is the only reason it
// exists), then the Integration tier in three parts (each a coverage-wrapped test step and its gate) and the merge of
// their coverage; the order is the order in ci.yml
string[] TestTokens() =>
[
    "dotnet build", "dotnet test", "dotnet run scripts/SkipGate.cs -- check",
    "dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj",
    "dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx",
    .. new[] { "consumer", "postgres", "rest" }.SelectMany(p => new[]
    {
        ".tools/dotnet-coverage collect --settings tests/integration-coverage.xml"
            + $" --output TestResults/integration-{p}.coverage",
        $"dotnet run scripts/SkipGate.cs -- check TestResults/integration-{p}.trx",
    }),
    ".tools/dotnet-coverage merge --output TestResults/integration.cobertura.xml",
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
    "dotnet run scripts/DependencyAudit.cs -- self-test",
    "dotnet build Neemle.OrmLite.slnx -c Release -warnaserror",
    "dotnet run scripts/DependencyAudit.cs -- check",
];

string[] PackageTokens() =>
[
    "dotnet pack Neemle.OrmLite.slnx",
    "dotnet run scripts/ReadmeCheck.cs -- self-test", "dotnet run scripts/ReadmeCheck.cs -- source",
    "dotnet run scripts/PackVersions.cs -- self-test", "dotnet run scripts/PackCheck.cs -- package artifacts",
    "dotnet run scripts/PackCheck.cs -- demo-guard-self-test", "dotnet run scripts/PackCheck.cs -- demo-guard",
];

List<string> Judge(string text)
{
    var f = new List<string>();
    var lines = Lines(text);
    var stages = Stages();
    var ids = Below(lines, "jobs:").Where(l => Indent(l) == 2).Select(l => l.Trim().TrimEnd(':')).ToList();
    foreach (var id in ids.Where(id => !stages.Any(s => s.Job == id)))
        f.Add("job `" + id + "` belongs to no stage (the stages are 1 static, 2 test, 3 package, 4 demo)");
    foreach (var stage in stages) JudgeStage(lines, stage, f);
    foreach (var l in lines.Where(l => l.Contains("continue-on-error", StringComparison.Ordinal)))
        f.Add("continue-on-error is not allowed: " + l.Trim());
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
    if (stage.Job == "static")
        foreach (var k in Enumerable.Range(0, at.Length).Where(k => at[k] >= 0))
            foreach (var c in Commands(steps[at[k]]).Where(c => Masks(c, stage.Tokens[k])))
                f.Add($"job {stage.Job}: the command `{c}` masks the exit code of `{stage.Tokens[k]}`");
    if (stage.Job == "static")
        foreach (var k in Enumerable.Range(0, at.Length).Where(k => at[k] >= 0))
            if (Commands(steps[at[k]]) is var commands && (commands.Count != 1 || commands[0] != stage.Tokens[k]))
                f.Add($"job {stage.Job}: the step for `{stage.Tokens[k]}` must run exactly that command, found: "
                    + Join(commands));
    if (stage.Job == "static")
        foreach (var s in at.Where(s => s >= 0).Where(s => steps[s].Any(l => l.StartsWith("        shell:",
                     StringComparison.Ordinal))))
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
      - run: dotnet run scripts/DependencyAudit.cs -- self-test
      - run: dotnet build Neemle.OrmLite.slnx -c Release -warnaserror
      - run: dotnet run scripts/DependencyAudit.cs -- check
  test:
    name: 2 test (.NET ${{ matrix.dotnet }})
    needs: static
    runs-on: ubuntu-latest
    steps:
      - run: dotnet build Neemle.OrmLite.slnx -c Release
      - name: Test
        run: >-
          dotnet test X --no-build
          -- xUnit.MaxParallelThreads=1
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx
      - run: dotnet test tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14/Neemle.OrmLite.Tests.Unit.Roslyn14.csproj -c Release --no-build
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx tests/unit-roslyn14-allowlist.txt
      - run: .tools/dotnet-coverage collect --settings tests/integration-coverage.xml --output TestResults/integration-consumer.coverage --output-format coverage 'dotnet test I'
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-consumer.trx a
      - run: .tools/dotnet-coverage collect --settings tests/integration-coverage.xml --output TestResults/integration-postgres.coverage --output-format coverage 'dotnet test I'
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-postgres.trx a
      - run: .tools/dotnet-coverage collect --settings tests/integration-coverage.xml --output TestResults/integration-rest.coverage --output-format coverage 'dotnet test I'
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-rest.trx a
      - run: .tools/dotnet-coverage merge --output TestResults/integration.cobertura.xml --output-format cobertura a b c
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
  demo-postgres:
    name: 4 demo-postgres
    needs: package
    runs-on: ubuntu-latest
    steps:
      - run: docker compose -f demo/compose.yaml up -d --wait --wait-timeout 120
      - run: |
          dotnet run --project demo -c Release --no-build | tee demo.log
          grep -qx 'demo ok' demo.log
""";

string Join(IEnumerable<string> items) => string.Join(" | ", items);

string Apply(string text, Case c)
{
    var lines = text.Split('\n').ToList();
    var at = lines.FindIndex(l => l.Contains(c.A, StringComparison.Ordinal));
    if (c.Op == "sub") return text.Replace(c.A, c.B, StringComparison.Ordinal);
    if (at < 0) return text;
    if (c.Op == "drop") return string.Join('\n', lines.Where(l => !l.Contains(c.A, StringComparison.Ordinal)));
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
    var ok = mutated != Good() && fails.Any(m => m.Contains(c.Expect, StringComparison.Ordinal));
    if (!ok)
        Console.Error.WriteLine($"SELF-TEST FAIL: {c.Name}: expected `{c.Expect}`, applied: {mutated != Good()}, got: "
            + (fails.Count == 0 ? "none" : string.Join(" | ", fails)));
    return ok;
}

int SelfTest()
{
    var good = Judge(Good());
    if (good.Count > 0) Console.Error.WriteLine("SELF-TEST FAIL: the fixture is refused: " + string.Join(" | ", good));
    var cases = Cases();
    var failed = cases.Count(c => !Holds(c)) + (good.Count > 0 ? 1 : 0);
    Console.WriteLine("self-test: 1 passing fixture and " + cases.Count + " mutated cases, " + failed + " failed");
    return failed == 0 ? 0 : 1;
}

// a case is name ~ operation ~ operand a ~ operand b ~ expected failure. The operations: sub (replace a by b, all
// occurrences), drop (remove the lines with a), ins (add the line b after the first line with a) and before (move the
// first line with a before the first line with b); \n in an operand is a line break. Besides the table, every step
// that a stage requires is removed once, so a gate step that nobody wrote a case for is still pinned.
List<Case> Cases()
{
    var table = CaseTable().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('~'))
        .Select(p => (p[0].Trim(), p[1], p[2].Replace("\\n", "\n"), p[3].Replace("\\n", "\n"), p[4])).ToList();
    var removed = Stages().SelectMany(s => s.Tokens).Distinct()
        .Select(t => ("a removed step: " + t, "drop", t, "", "no step running `" + t + "`"));
    return table.Concat(removed).ToList();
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
    the ReadmeCheck source first~before~ReadmeCheck.cs -- source~ReadmeCheck.cs -- self-test~must come after
    the gate of the test job before the tests~before~SkipGate.cs -- check~- name: Test~must come after
    the harness step before the main gate~before~Roslyn14.csproj~check TestResults/tests.trx~must come after
    the harness gate before the harness step~before~check TestResults/unit-roslyn14.trx~Roslyn14.csproj~must come after
    the harness step after the Integration tier~before~- run: .tools/dotnet-coverage collect --settings tests/integration-coverage.xml --output TestResults/integration-consumer.coverage~Roslyn14.csproj~must come after
    an if on the harness step~ins~Roslyn14.csproj~        if: false~a gate that can be skipped
    an if on the harness gate~ins~check TestResults/unit-roslyn14.trx~        if: false~a gate that can be skipped
    an always on the harness step~ins~Roslyn14.csproj~        if: always()~a gate that can be skipped
    the harness gate on the Unit lists~sub~check TestResults/unit-roslyn14.trx tests/unit-roslyn14-allowlist.txt~check TestResults/unit.trx tests/unit-allowlist.txt~no step running `dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx`
    no retention days~drop~retention-days: 7~~needs a `retention-days:` of 1 to 14
    retention days of ninety~sub~retention-days: 7~retention-days: 90~needs a `retention-days:` of 1 to 14
    retention days that is no number~sub~retention-days: 7~retention-days: soon~needs a `retention-days:` of 1 to 14
    """;
