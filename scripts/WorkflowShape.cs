#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
// Workflow-shape guard for .github/workflows/ci.yml, tests/compose.yaml and demo/compose.yaml. The audit finding behind
// it (B54) is that a green build hid skipped PostgreSQL tests; this guard fails when an edit drops the compose step,
// the variable, the logger or the gate step, loosens either compose file (image tag, exec-form health check, every
// port on loopback, no network_mode, tmpfs), or the supply-chain posture of the workflow (triggers, permissions,
// action pins, runner class, no ORMLITE_TEST_PG_* override of the image policy). The Integration tier (a step running
// `dotnet test tests/Integration/`) may run against the same server in a step after the main gate: that step sets the
// variable, writes a TRX of its own and is followed by a gate on that TRX with --require-postgres, so its PostgreSQL
// classes cannot be skipped either. A tier project runs in ONE step with no `--filter`, or in several steps whose
// `--filter` values are a complete partition (every test matches exactly one filter, ORML-592: the Integration tier is
// three parts, each with its own TRX, coverage file and gate); a filter that leaves a hole or overlaps another is refused.
// A step of the Integration project counts in that partition whether or not it sets the variable, and a step that runs
// tests, a gate or a coverage step may not hide its exit code (`|| true`, a pipe, `set +e`, `shell:`). The build and compose steps, every `dotnet test` step and every
// `SkipGate.cs -- check` step of job test (the main, zone, ports and each tier's; the variable is read only for the
// steps that set it, and the steps and gates that set none are the rows of GateTable() in scripts/StageShape.cs)
// and job test itself run unconditionally: no `if:` other than `success()` (ADR e8c50bcc D14.6). Other steps, such as
// the artifact upload, may keep `if: always()`. Two rules belong to the further servers of tests/compose.yaml,
// postgres-ext (ORML-440) and postgres-18 (ORML-441), which are judged one by one and each have a connection variable
// on the Integration step of the Postgres part: job test has a step of its own that logs every image of the compose
// file (every `config --images` of it, no service named) after the compose step and before the first `dotnet test`,
// and the compose step of job aot-smoke names the service `postgres` and nothing of postgres-ext or postgres-18, while
// the compose step of job test names every service of the file or none (a step that starts the first server only is
// refused).
// The self-test refuses a row that is written twice (a copy would keep the count right when one of the two is deleted).
//   dotnet run scripts/WorkflowShape.cs -- check [<ci.yml> [<tests-compose> [<demo-compose>]]]
//                                                               exit 0 pass, 1 shape failure, 2 usage
//   dotnet run scripts/WorkflowShape.cs -- self-test          no workflow needed; every assertion has a negative case
// scripts/StepShape.cs guards the zone step and the thread cap of the test step; scripts/StageShape.cs guards the
// stages (the job names, the needs, the guard steps of the static stage), so here job test must need `static`.
// The reader understands the block-YAML subset ci.yml uses (no anchors, no flow style) and fails closed on the rest.
using Case = (string Name, string Kind, string A, string B, string Expect);
using Node = (int Line, int Col, string Key, string Value, int Parent);

const string OutputCheck = "dotnet run scripts/CapabilityCheck.cs -- output demo.log";

if (args.Length == 1 && args[0] == "self-test") return SelfTest();
if (args.Length is >= 1 and <= 4 && args[0] == "check") return Check(args[1..]);
Console.Error.WriteLine("usage: WorkflowShape.cs check [<ci.yml> [<tests-compose> [<demo-compose>]]] | self-test");
return 2;

string Root()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
    throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
}

int Check(string[] given)
{
    var root = Root();
    var paths = new[] { ".github/workflows/ci.yml", "tests/compose.yaml", "demo/compose.yaml" }
        .Select(p => Path.Combine(root, p)).ToArray();
    for (var i = 0; i < given.Length; i++) paths[i] = given[i];
    var missing = paths.Where(p => !File.Exists(p)).ToList();
    foreach (var p in missing) Console.Error.WriteLine("FAIL: the file " + p + " does not exist");
    if (missing.Count > 0) return 1;
    var t = paths.Select(p => File.ReadAllText(p)).ToList();
    var fails = Judge(t[0], t[1], t[2]);
    foreach (var message in fails) Console.Error.WriteLine("FAIL: " + message);
    if (fails.Count == 0) Console.WriteLine("PASS: the workflow keeps the compose step, the variable and the gate.");
    return fails.Count == 0 ? 0 : 1;
}

List<string> Judge(string text, string compose, string demoCompose)
{
    var f = new List<string>();
    Compose(compose, "tests/compose.yaml", ("${ORMLITE_TEST_PG_IMAGE:-neemle/pg.lite:", "}"), f);
    Compose(demoCompose, "demo/compose.yaml", ("neemle/pg.lite:", ""), f);
    ComposeOfficial(compose, "postgres-ext", "ORMLITE_TEST_PG_EXT_IMAGE", f);
    ComposeOfficial(compose, "postgres-18", "ORMLITE_TEST_PG_18_IMAGE", f);
    var n = Parse(text, f);
    Duplicates(n, f);
    Triggers(n, f);
    Permissions(n, f);
    Uses(n, f);
    foreach (var line in text.Split('\n').Where(l => !l.TrimStart().StartsWith('#')))
        if (line.Contains("secrets.") || line.Contains("secrets["))
            f.Add("the workflow references a secret: " + line.Trim());
    var jobs = Kid(n, 0, "jobs");
    var test = Kid(n, jobs, "test");
    if (test < 0) f.Add("there is no job `test` under `jobs`");
    else TestJob(n, test, ServiceNames(compose), f);
    DemoPostgres(n, Kid(n, jobs, "demo-postgres"), f);
    DemoSqlite(n, Kid(n, jobs, "demo-sqlite"), f);
    AotSmoke(n, Kid(n, jobs, "aot-smoke"), f);
    return f;
}

// ---- reading: an indentation tree of (line, column, key, value, parent); node 0 is the root, a list item is "-" ----

List<Node> Parse(string text, List<string> f)
{
    var n = new List<Node> { (0, -1, "", "", -1) };
    var stack = new List<int> { 0 };
    var block = -1;
    var no = 0;
    foreach (var raw in text.Split('\n'))
    {
        no++;
        var line = raw.TrimEnd('\r');
        if (line.Trim().Length == 0) continue;
        if (block >= 0 && line.Length - line.TrimStart(' ').Length > n[block].Col)
        {
            var b = n[block];
            n[block] = (b.Line, b.Col, b.Key, b.Value + (b.Value.Length > 0 ? "\n" : "") + line.Trim(), b.Parent);
            continue;
        }
        block = ReadLine(n, stack, no, line, f);
    }
    return n;
}

int ReadLine(List<Node> n, List<int> stack, int no, string line, List<string> f)
{
    var trimmed = line.TrimStart(' ', '\t');
    var lead = line[..(line.Length - trimmed.Length)];
    if (lead.Contains('\t')) f.Add($"line {no}: a TAB in the indentation");
    if (lead.Contains('\t') || trimmed.StartsWith('#')) return -1;
    if (trimmed != "-" && !trimmed.StartsWith("- ", StringComparison.Ordinal))
        return ReadKey(n, stack, (no, lead.Length), trimmed, f);
    var item = Add(n, stack, (no, lead.Length), "-", "");
    var rest = trimmed[1..].TrimStart();
    if (rest.StartsWith("- ", StringComparison.Ordinal)) f.Add($"line {no}: a nested list item cannot be read");
    if (rest.Length == 0) return -1;
    if (Split(rest) is not null) return ReadKey(n, stack, (no, lead.Length + trimmed.Length - rest.Length), rest, f);
    n[item] = (no, lead.Length, "-", Unquote(rest), n[item].Parent);
    return -1;
}

int ReadKey(List<Node> n, List<int> stack, (int No, int Col) at, string text, List<string> f)
{
    var pair = Split(text);
    if (pair is null)
    {
        f.Add($"line {at.No}: cannot be read as `key: value`: {text}");
        return -1;
    }
    var (key, value) = pair.Value;
    var isBlock = value.StartsWith('|') || value.StartsWith('>');
    var index = Add(n, stack, at, key, isBlock ? "" : value);
    return isBlock ? index : -1;
}

int Add(List<Node> n, List<int> stack, (int No, int Col) at, string key, string value)
{
    while (n[stack[^1]].Col >= at.Col) stack.RemoveAt(stack.Count - 1);
    n.Add((at.No, at.Col, key, value, stack[^1]));
    stack.Add(n.Count - 1);
    return n.Count - 1;
}

(string Key, string Value)? Split(string rest)
{
    var i = rest.IndexOf(": ", StringComparison.Ordinal);
    var key = i >= 0 ? rest[..i] : rest.EndsWith(':') ? rest[..^1] : "";
    if (key.Length == 0 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')) return null;
    return (key, i >= 0 ? Unquote(rest[(i + 2)..].Trim()) : "");
}

string Unquote(string v) => v.Length >= 2 && v[0] == v[^1] && v[0] is '"' or '\'' ? v[1..^1] : v;

// ---- queries: a missing node is -1 and every query on it finds nothing ----

int Kid(List<Node> n, int parent, string key) => parent < 0 ? -1 : n.FindIndex(x => x.Parent == parent && x.Key == key);

List<int> Kids(List<Node> n, int parent) =>
    parent < 0 ? [] : Enumerable.Range(0, n.Count).Where(i => n[i].Parent == parent).ToList();

List<int> Under(List<Node> n, int root)
{
    var found = new List<int>();
    var todo = new Stack<int>(Kids(n, root));
    while (todo.Count > 0)
    {
        found.Add(todo.Pop());
        foreach (var k in Kids(n, found[^1])) todo.Push(k);
    }
    return found;
}

string Text(List<Node> n, int i) => i < 0 ? "" : n[i].Value.Replace('\n', ' ');

string Run(List<Node> n, int step) => Text(n, Kid(n, step, "run"));

// ---- assertions on the whole file ----

void Duplicates(List<Node> n, List<string> f)
{
    foreach (var g in n.GroupBy(x => (x.Parent, x.Key)).Where(g => g.Count() > 1 && g.Key.Key != "-"))
        f.Add($"line {g.Skip(1).First().Line}: the key `{g.Key.Key}` appears twice under one parent");
}

void Triggers(List<Node> n, List<string> f)
{
    var on = Kid(n, 0, "on");
    if (on < 0) f.Add("the workflow has no `on:` trigger block");
    var names = on >= 0 && n[on].Value.Length > 0 ? [n[on].Value] : Kids(n, on).Select(i => n[i].Key).ToList();
    foreach (var name in names.Where(name => name is not ("push" or "pull_request")))
        f.Add("the trigger `" + name + "` is not allowed (only push and pull_request)");
}

void Permissions(List<Node> n, List<string> f)
{
    if (Kid(n, 0, "permissions") < 0) f.Add("the workflow has no top-level `permissions:` block");
    foreach (var i in Enumerable.Range(0, n.Count).Where(i => n[i].Key == "permissions"))
    {
        var values = n[i].Value.Length > 0 ? [n[i].Value] : Kids(n, i).Select(k => n[k].Value).ToList();
        foreach (var v in values.Where(v => v is not ("read" or "none" or "read-all")))
            f.Add($"line {n[i].Line}: the permission value `{v}` is not read");
    }
}

void Uses(List<Node> n, List<string> f)
{
    foreach (var x in n.Where(x => x.Key == "uses" && !FirstParty(x.Value)))
        f.Add($"line {x.Line}: `uses: {x.Value}` is not a first-party action pinned as actions/<name>@v<digits>");
}

bool FirstParty(string v)
{
    var at = v.IndexOf('@');
    if (at < 0 || v.IndexOf('@', at + 1) >= 0 || !v.StartsWith("actions/", StringComparison.Ordinal)) return false;
    var name = v[8..at];
    var named = name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    return named && IsMajor(v[(at + 1)..]);
}

bool IsMajor(string tag) => tag.Length > 1 && tag[0] == 'v' && tag[1..].All(char.IsAsciiDigit);

// ---- assertions on tests/compose.yaml and demo/compose.yaml, the servers the CI jobs start ----

void Compose(string text, string label, (string Prefix, string Suffix) form, List<string> f)
{
    var n = Parse(text, f);
    var pg = Kid(n, Kid(n, 0, "services"), "postgres");
    if (pg < 0)
    {
        f.Add(label + " has no services.postgres");
        return;
    }
    ImageForm(n, pg, label, form, f);
    var check = Text(n, Kid(n, Kid(n, pg, "healthcheck"), "test"));
    if (!check.StartsWith("[\"CMD\",", StringComparison.Ordinal) || !check.Contains("--healthcheck"))
        f.Add(label + " health check is not the exec form of postgres --healthcheck (no shell)");
    Exposure(n, pg, label, f);
    if (Kid(n, pg, "tmpfs") < 0) f.Add(label + " keeps its data in no tmpfs");
}

// A further test server of tests/compose.yaml from the official image: postgres-ext (ORML-440) and postgres-18
// (ORML-441), each judged on its own by this one routine: the alpine major-line tag, an exec-form pg_isready over TCP
// (the entrypoint's temporary server listens on the socket only, so a socket check would report healthy too early),
// loopback ports, and one tmpfs on /var/lib/postgresql, the directory the image declares as its volume (a tmpfs below
// it would leave an anonymous volume), with no volumes key of its own, and `POSTGRES_HOST_AUTH_METHOD: trust` (the
// official image does not start without a password). The label names the service in every message.
void ComposeOfficial(string text, string service, string imageVariable, List<string> f)
{
    var label = "tests/compose.yaml " + service;
    var n = Parse(text, []);
    var official = Kid(n, Kid(n, 0, "services"), service);
    if (official < 0)
    {
        f.Add("tests/compose.yaml has no " + service + " service");
        return;
    }
    ImageForm(n, official, label, ("${" + imageVariable + ":-postgres:", "-alpine}"), f);
    var check = Text(n, Kid(n, Kid(n, official, "healthcheck"), "test"));
    if (!check.StartsWith("[\"CMD\",", StringComparison.Ordinal) || !check.Contains("\"pg_isready\"")
        || !check.Contains("\"-h\", \"127.0.0.1\""))
        f.Add(label + " health check is not the exec form of pg_isready over TCP (-h 127.0.0.1)");
    Exposure(n, official, label, f);
    if (!Kids(n, Kid(n, official, "tmpfs")).Any(i => n[i].Value == "/var/lib/postgresql"))
        f.Add(label + " has no tmpfs on /var/lib/postgresql");
    if (Kid(n, official, "volumes") >= 0) f.Add(label + " declares volumes (`down` must leave no volume behind)");
    if (Text(n, Kid(n, Kid(n, official, "environment"), "POSTGRES_HOST_AUTH_METHOD")) != "trust")
        f.Add(label + " has no `POSTGRES_HOST_AUTH_METHOD: trust` under environment "
            + "(the official image does not start without a password)");
}

void ImageForm(List<Node> n, int service, string label, (string Prefix, string Suffix) form, List<string> f)
{
    var image = Text(n, Kid(n, service, "image"));
    if (!MajorLine(image, form))
        f.Add(label + " image `" + image + "` is not " + form.Prefix + "<major>" + form.Suffix);
}

void Exposure(List<Node> n, int service, string label, List<string> f)
{
    var ports = Kids(n, Kid(n, service, "ports")).Select(i => n[i].Value).ToList();
    if (ports.Count == 0 || !ports.All(v => v.StartsWith("127.0.0.1:", StringComparison.Ordinal)))
        f.Add(label + " does not publish every port on 127.0.0.1 only");
    if (Kid(n, service, "network_mode") >= 0) f.Add(label + " must not set network_mode (loopback bypass)");
}

// ---- assertions on job `test` and job `demo-postgres` ----

void TestJob(List<Node> n, int job, List<string> services, List<string> f)
{
    var timeout = Text(n, Kid(n, job, "timeout-minutes"));
    if (timeout.Length == 0 || !timeout.All(char.IsAsciiDigit)) f.Add("job test has no numeric timeout-minutes");
    var runsOn = Kid(n, job, "runs-on");
    var labels = Text(n, runsOn) + string.Concat(Under(n, runsOn).Select(i => n[i].Value));
    if (runsOn < 0) f.Add("job test has no runs-on");
    if (labels.Contains("self-hosted", StringComparison.OrdinalIgnoreCase))
        f.Add("job test runs on a self-hosted runner (trust authentication is accepted on hosted runners only)");
    if (Text(n, Kid(n, job, "needs")) != "static") f.Add("job test must have `needs: static`");
    Unconditional(n, job, f);
    foreach (var i in Under(n, job).Where(i => n[i].Key == "continue-on-error"))
        f.Add($"line {n[i].Line}: continue-on-error inside job test");
    Steps(n, job, services, f);
    Masked(n, job, f);
    Variable(n, job, f);
}

// A step that runs tests, a skip gate or a coverage step must fail the job when its command fails: no `|| true`, no
// pipe (the default shell has no pipefail), no `; true`, `set +e` or `exit 0`, and no `shell:` key that changes how the
// exit code is read (ORML-592 review F1: a skip or a red part would turn green). `continue-on-error` is refused above.
void Masked(List<Node> n, int job, List<string> f)
{
    var hiders = new[] { "|", "set +e", "exit 0", "; true", ";true", "; :", ";:" };
    foreach (var s in Kids(n, Kid(n, job, "steps")))
    {
        var run = WithoutFilterValue(Run(n, s));
        if (!new[] { "dotnet test", "SkipGate.cs -- check", "dotnet-coverage", "CoverageGate.cs -- check" }
                .Any(t => run.Contains(t, StringComparison.Ordinal)))
            continue;
        foreach (var token in hiders.Where(t => run.Contains(t, StringComparison.Ordinal)))
            f.Add($"line {n[s].Line}: a step that runs tests, a gate or a coverage step hides its exit code with `{token}`");
        if (Kid(n, s, "shell") >= 0)
            f.Add($"line {n[s].Line}: a step that runs tests, a gate or a coverage step has a `shell:` key, which can change how its exit code is read");
    }
}

string WithoutFilterValue(string run)
{
    var at = run.IndexOf("--filter \"", StringComparison.Ordinal);
    if (at < 0) return run;
    var open = at + "--filter \"".Length;
    var close = run.IndexOf('"', open);
    return close < 0 ? run : run[..open] + run[close..];
}

// a major-line tag only: the prefix, digits, the suffix; no patch, no digest, never latest
bool MajorLine(string image, (string Prefix, string Suffix) form) =>
    image.StartsWith(form.Prefix, StringComparison.Ordinal) && image.EndsWith(form.Suffix, StringComparison.Ordinal)
    && image.Length > form.Prefix.Length + form.Suffix.Length
    && image[form.Prefix.Length..^form.Suffix.Length].All(char.IsAsciiDigit);

int Find(List<Node> n, List<int> steps, string token) =>
    steps.FindIndex(s => Run(n, s).Contains(token, StringComparison.Ordinal));

// A gate step is found by the structure of its command, never by a substring of its run text (ORML-160, R4-F4): the
// words of the run begin `dotnet run scripts/SkipGate.cs -- check`. A step that only mentions that text (an `echo`, a
// comment, a later argument) is no gate, and Steps refuses it by name so it cannot sit beside the real one.
string[] Words(string run) => run.Split([' ', '\n', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);

string[]? GateWords(string run) =>
    Words(run) is var w && w.Length >= 5 && w[0] == "dotnet" && w[1] == "run" && w[2] == "scripts/SkipGate.cs"
    && w[3] == "--" && w[4] == "check" ? w : null;

int FindGate(List<Node> n, List<int> steps, int from = 0) =>
    steps.FindIndex(from, s => GateWords(Run(n, s)) is not null);

void Steps(List<Node> n, int job, List<string> services, List<string> f)
{
    const string GateMark = "SkipGate.cs -- check";
    var steps = Kids(n, Kid(n, job, "steps"));
    var order = new[] { "dotnet build", "-f tests/compose.yaml up -d --wait", "dotnet test", "SkipGate.cs -- check" };
    var at = new[] { Find(n, steps, order[0]), Find(n, steps, order[1]), MainTest(n, steps), MainGate(n, steps) };
    foreach (var s in steps.Where(s => Run(n, s).Contains(GateMark, StringComparison.Ordinal)
        && GateWords(Run(n, s)) is null))
        f.Add($"line {n[s].Line}: a step mentions `{GateMark}` without running it (a gate is the step whose command "
            + "is `dotnet run scripts/SkipGate.cs -- check`, so a decoy cannot stand in for it)");
    for (var k = 0; k < order.Length; k++)
        if (at[k] < 0) f.Add("job test has no step running `" + order[k] + "`");
        else if (k > 0 && at[k - 1] >= at[k])
            f.Add("the step `" + order[k] + "` must come after `" + order[k - 1] + "`");
    var runsTests = steps.Where(s => order[2..].Any(token => Run(n, s).Contains(token, StringComparison.Ordinal)));
    foreach (var s in at.Where(s => s >= 0).Select(s => steps[s]).Union(runsTests)) Unconditional(n, s, f);
    if (at[3] >= 0) Tiers(n, steps, at[3], f);
    if (at[2] >= 0) TestStep(n, steps[at[2]], f);
    if (at[3] >= 0) GateStep(Run(n, steps[at[3]]), f);
    ImageLog(n, steps, (at[1], at[2]), services, f);
    if (at[1] >= 0) ComposeStarts(n, steps[at[1]], services, f);
}

int AfterServers(List<Node> n, List<int> steps) => Find(n, steps, "-f tests/compose.yaml up -d --wait") + 1;

int MainTest(List<Node> n, List<int> steps) =>
    steps.FindIndex(AfterServers(n, steps), s => Run(n, s).Contains("dotnet test", StringComparison.Ordinal));

int MainGate(List<Node> n, List<int> steps) => FindGate(n, steps, AfterServers(n, steps));

// The compose step of job test starts every service of tests/compose.yaml: it names none of them or all of them. The
// Integration step of the Postgres part needs the second and the third server, so a step that names only some of the
// services would pass every other rule here and fail the tests on a refused connection (ORML-441 review A-F1).
void ComposeStarts(List<Node> n, int step, List<string> services, List<string> f)
{
    var words = Run(n, step).Split([' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
    var named = services.Where(s => words.Contains(s)).ToList();
    if (named.Count > 0 && named.Count < services.Count)
        f.Add($"line {n[step].Line}: the compose step of job test must start every service of tests/compose.yaml "
            + $"(it names only {string.Join(", ", named)}; name none or all {services.Count})");
}

// The step that logs what every image of tests/compose.yaml resolved to (the compose header and docs/development.md
// name it as the place the second server's image id and digest are read, ORML-440), after the compose step pulled them.
void ImageLog(List<Node> n, List<int> steps, (int Up, int Test) at, List<string> services, List<string> f)
{
    const string listing = "-f tests/compose.yaml config --images";
    var log = steps.FindIndex(s => Run(n, s).Contains(listing, StringComparison.Ordinal)
        && Run(n, s).Contains("docker image inspect", StringComparison.Ordinal));
    if (log < 0)
    {
        f.Add("job test has no step logging the images of tests/compose.yaml "
            + "(`-f tests/compose.yaml config --images` with `docker image inspect`)");
        return;
    }
    var run = Run(n, steps[log]);
    for (var from = run.IndexOf(listing, StringComparison.Ordinal); from >= 0;
        from = run.IndexOf(listing, from + 1, StringComparison.Ordinal))
    {
        var after = run[(from + listing.Length)..].TrimStart();
        var word = new string(after.TakeWhile(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());
        if (services.Contains(word))
            f.Add($"line {n[steps[log]].Line}: the step that logs the images of tests/compose.yaml must not name a "
                + $"service (`{word}`) after `config --images` (every service, postgres-ext included, is logged)");
    }
    if (run.Contains("dotnet test", StringComparison.Ordinal))
        f.Add($"line {n[steps[log]].Line}: the step that logs the images of tests/compose.yaml must be a step of its "
            + "own, before the first `dotnet test` (a failing run names its image)");
    if (at.Up >= 0 && log < at.Up)
        f.Add("the step that logs the images of tests/compose.yaml must come after the compose step");
    if (at.Test >= 0 && log > at.Test)
        f.Add("the step that logs the images of tests/compose.yaml must come before the first `dotnet test` "
            + "after the compose step (a failing run names its image)");
    Unconditional(n, steps[log], f);
}

// the service names of a compose file (the three fixed names when it cannot be read: a name is only used to tell a
// service named after `config --images` from the shell that follows it)
List<string> ServiceNames(string compose)
{
    var n = Parse(compose, []);
    var names = Kids(n, Kid(n, 0, "services")).Select(i => n[i].Key).ToList();
    return names.Count > 0 ? names : ["postgres", "postgres-ext", "postgres-18"];
}

// The AOT job needs one server only, the first (the typed joins), so its compose step names the service `postgres` and
// the unused postgres-ext and postgres-18 containers are neither pulled nor started (ORML-440, ORML-441).
void AotSmoke(List<Node> n, int job, List<string> f)
{
    if (job < 0)
    {
        f.Add("there is no job `aot-smoke` under `jobs`");
        return;
    }
    var steps = Kids(n, Kid(n, job, "steps"));
    var up = steps.Where(s => Run(n, s).Contains("-f tests/compose.yaml up", StringComparison.Ordinal)).ToList();
    if (up.Count == 0) f.Add("job aot-smoke has no step running `-f tests/compose.yaml up`");
    foreach (var s in up.Where(s => Run(n, s).Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1] != "postgres"))
        f.Add($"line {n[s].Line}: the aot-smoke compose step must name only the service `postgres` as its last "
            + "word (it would start a server the job does not use)");
    // nothing of the further servers may appear anywhere in the job: not in a compose word before the service, not in
    // a later `compose start`, not in a key or value that names a service (their connection variables,
    // ORMLITE_TEST_POSTGRES_EXT and ORMLITE_TEST_POSTGRES_18, are refused outside the Integration steps by Variable)
    foreach (var service in new[] { "postgres-ext", "postgres-18" })
        foreach (var i in Under(n, job).Where(i => n[i].Key.Contains(service, StringComparison.Ordinal)
            || n[i].Value.Contains(service, StringComparison.Ordinal)))
            f.Add($"line {n[i].Line}: job aot-smoke must not mention {service} (the job uses the first server only)");
}

// ---- tier steps: a `dotnet test` after the main gate that sets the variable, with its own TRX and its own gate ----

bool SetsVariable(List<Node> n, int step) => Kid(n, Kid(n, step, "env"), "ORMLITE_TEST_POSTGRES") >= 0;

List<int> Tiers(List<Node> n, List<int> steps, int gate, List<string> f)
{
    var tiers = new List<int>();
    var filtered = new Dictionary<string, List<(int Line, string? Filter)>>(StringComparer.Ordinal);
    for (var s = gate + 1; s < steps.Count; s++)
    {
        var run = Run(n, steps[s]);
        if (!SetsVariable(n, steps[s]) && run.Contains("dotnet test tests/Integration/", StringComparison.Ordinal))
        {
            // a step of the Integration project without the variable is still a step of its partition (ORML-592 review F5)
            f.Add($"line {n[steps[s]].Line}: the Integration test step does not set ORMLITE_TEST_POSTGRES (its PostgreSQL classes would skip)");
            var bare = ProjectOf(run);
            if (IntegrationZone(n, steps[s])) continue;
            if (!filtered.TryAdd(bare, [(n[steps[s]].Line, FilterOf(run))])) filtered[bare].Add((n[steps[s]].Line, FilterOf(run)));
            continue;
        }
        if (!SetsVariable(n, steps[s]) || !run.Contains("dotnet test", StringComparison.Ordinal)) continue;
        var line = n[steps[s]].Line;
        if (!Text(n, Kid(n, Kid(n, steps[s], "env"), "ORMLITE_TEST_POSTGRES")).StartsWith("Host=", StringComparison.Ordinal))
            f.Add($"line {line}: the tier test step does not set ORMLITE_TEST_POSTGRES to Host=...");
        foreach (var token in new[] { "--no-build", "--results-directory TestResults", "--blame-crash", "--blame-hang-timeout" })
            if (!run.Contains(token, StringComparison.Ordinal))
                f.Add($"line {line}: the tier test step lacks `{token}`");
        var project = ProjectOf(run);
        if (!IntegrationZone(n, steps[s]) && !filtered.TryAdd(project, [(line, FilterOf(run))]))
            filtered[project].Add((line, FilterOf(run)));
        var at = run.IndexOf("trx;LogFileName=", StringComparison.Ordinal);
        var trx = at < 0 ? "" : new string(run[(at + "trx;LogFileName=".Length)..].TakeWhile(c => c != '"' && c != ' ').ToArray());
        var own = trx.Length == 0 || trx == "tests.trx" ? -1 : steps.FindIndex(s + 1, g =>
            GateWords(Run(n, g)) is { Length: >= 6 } w && w[5] == "TestResults/" + trx && w.Contains("--require-postgres"));
        if (own < 0)
        {
            f.Add($"line {line}: the tier test step has no gate step checking its own TRX with --require-postgres");
            continue;
        }
        tiers.Add(steps[s]);
    }
    foreach (var (project, runs) in filtered) Partition(project, runs, f);
    return tiers;
}

bool IntegrationZone(List<Node> n, int step) =>
    Kid(n, Kid(n, step, "env"), "TZ") >= 0 && Run(n, step).Contains("LogFileName=integration-zone.trx", StringComparison.Ordinal);

// ---- the filters of a tier project: one step with none, or several that are a complete partition of its tests ----

string ProjectOf(string run)
{
    var at = run.IndexOf("dotnet test ", StringComparison.Ordinal);
    return at < 0 ? "" : run[(at + "dotnet test ".Length)..].Split(' ', 2)[0];
}

// null when the step has no --filter, else its value (the quoted text, or the word), "" when it cannot be read
string? FilterOf(string run)
{
    var at = run.IndexOf("--filter", StringComparison.Ordinal);
    if (at < 0) return null;
    var rest = run[(at + "--filter".Length)..].TrimStart();
    if (rest.StartsWith('"')) return rest.IndexOf('"', 1) is var end and > 0 ? rest[1..end] : "";
    return rest.Split(' ', 2)[0];
}

void Partition(string project, List<(int Line, string? Filter)> runs, List<string> f)
{
    var plain = runs.Where(r => r.Filter is null).ToList();
    var cut = runs.Where(r => r.Filter is not null).ToList();
    if (cut.Count == 0) return;
    if (plain.Count > 0)
    {
        foreach (var r in cut)
            f.Add($"line {r.Line}: the tier test step must not use --filter while another step runs {project} whole");
        return;
    }
    var parsed = cut.Select(r => Conjunction(r.Filter!)).ToList();
    if (parsed.Any(p => p is null) || !Complete(parsed!, []))
        foreach (var r in cut)
            f.Add($"line {r.Line}: the tier test step must not use --filter, unless the filters of the steps that run "
                + $"{project} are a complete partition of its tests (every test matches exactly one of them): "
                + string.Join(" | ", cut.Select(c => c.Filter)));
}

// `FullyQualifiedName~token` and `FullyQualifiedName!~token` joined by `&`; anything else cannot be reasoned about
List<(string Token, bool Has)>? Conjunction(string filter)
{
    var literals = new List<(string Token, bool Has)>();
    foreach (var part in filter.Split('&'))
    {
        var has = part.StartsWith("FullyQualifiedName~", StringComparison.Ordinal);
        if (!has && !part.StartsWith("FullyQualifiedName!~", StringComparison.Ordinal)) return null;
        var token = part[(has ? "FullyQualifiedName~".Length : "FullyQualifiedName!~".Length)..];
        if (token.Length == 0 || token.IndexOfAny(['|', '(', ')', '=', '!', '~', '\\', '"', ' ']) >= 0) return null;
        literals.Add((token, has));
    }
    return literals;
}

// true when every assignment of the tokens (each token present in a test's name or not) satisfies exactly one filter
bool Complete(List<List<(string Token, bool Has)>> filters, Dictionary<string, bool> assigned)
{
    var live = filters.Where(x => x.All(l => !assigned.TryGetValue(l.Token, out var v) || v == l.Has)).ToList();
    if (live.Count == 0) return false;
    if (live.Any(x => x.All(l => assigned.ContainsKey(l.Token)))) return live.Count == 1;
    var token = live.SelectMany(x => x).First(l => !assigned.ContainsKey(l.Token)).Token;
    return new[] { true, false }.All(v => Complete(filters, new Dictionary<string, bool>(assigned) { [token] = v }));
}

// A required step or job runs unconditionally: no `if:` at all, or exactly `success()`, the default written out.
// Anything else (`false`, `${{ false }}`, `0`, an expression, `always()`, `cancelled()`) can switch it off or run it
// on failure.
void Unconditional(List<Node> n, int node, List<string> f)
{
    if (Text(n, Kid(n, node, "if")) is { Length: > 0 } c && c != "success()")
        f.Add($"line {n[node].Line}: {(n[node].Key == "-" ? "a step" : "job " + n[node].Key)} has `if: {c}`");
}

void TestStep(List<Node> n, int step, List<string> f)
{
    var value = Text(n, Kid(n, Kid(n, step, "env"), "ORMLITE_TEST_POSTGRES"));
    if (!value.StartsWith("Host=", StringComparison.Ordinal))
        f.Add("the test step does not set ORMLITE_TEST_POSTGRES to a non-blank Host=... value at step level");
    var run = Run(n, step);
    foreach (var token in new[] { "--no-build", "trx;LogFileName=tests.trx", "--results-directory TestResults",
        "--blame-crash", "--blame-hang-timeout" })
        if (!run.Contains(token, StringComparison.Ordinal)) f.Add("the test step lacks `" + token + "`");
    if (run.Contains("--filter", StringComparison.Ordinal)) f.Add("the test step must not use --filter");
}

void GateStep(string run, List<string> f)
{
    foreach (var token in new[] { "check TestResults/tests.trx", "tests/skip-allowlist.txt", "--require-postgres" })
        if (!run.Contains(token, StringComparison.Ordinal)) f.Add("the gate step lacks `" + token + "`");
}

// The variable belongs on the env of the main test step and of the Integration-tier test step of job test, nowhere else.
// ORMLITE_TEST_POSTGRES_EXT (the postgres-ext server, ORML-440) and ORMLITE_TEST_POSTGRES_18 (the postgres-18 server,
// ORML-441) belong on the env of the Integration-project steps that run the Postgres-named classes, and on each of them
// (they would skip the trigram class, or the standard_conforming_strings class, without it).
void Variable(List<Node> n, int job, List<string> f)
{
    var steps = Kids(n, Kid(n, job, "steps"));
    var test = MainTest(n, steps);
    var gate = MainGate(n, steps);
    var tiers = gate >= 0 ? Tiers(n, steps, gate, []) : [];
    var integration = tiers.Where(s => Run(n, s).Contains("dotnet test tests/Integration/", StringComparison.Ordinal));
    var owners = integration.Append(test >= 0 ? steps[test] : -2).ToHashSet();
    foreach (var i in Enumerable.Range(0, n.Count).Where(i => n[i].Key == "ORMLITE_TEST_POSTGRES"))
        if (n[n[i].Parent].Key != "env" || test < 0 || !owners.Contains(n[n[i].Parent].Parent))
            f.Add($"line {n[i].Line}: ORMLITE_TEST_POSTGRES belongs on the env of the test step of job test only");
    ConnectionVariable(n, steps, "ORMLITE_TEST_POSTGRES_EXT", "postgres-ext", "its trigram class would skip", f);
    ConnectionVariable(n, steps, "ORMLITE_TEST_POSTGRES_18", "postgres-18",
        "its standard_conforming_strings class would skip", f);
    foreach (var x in n.Where(x => x.Key.StartsWith("ORMLITE_TEST_PG_", StringComparison.Ordinal)))
        f.Add($"line {x.Line}: {x.Key} must not be set in ci.yml (the defaults of tests/compose.yaml are the policy)");
}

void ConnectionVariable(List<Node> n, List<int> steps, string name, string service, string skips, List<string> f)
{
    var runners = steps.Where(s => Run(n, s).Contains("dotnet test tests/Integration/", StringComparison.Ordinal)
        && PostgresPart(FilterOf(Run(n, s)))).ToHashSet();
    foreach (var s in runners)
    {
        var at = Kid(n, Kid(n, s, "env"), name);
        if (at < 0)
            f.Add($"line {n[s].Line}: {name} is not set on the Integration test step that runs the Postgres classes "
                + $"({skips})");
        else if (!Text(n, at).StartsWith("Host=", StringComparison.Ordinal))
            f.Add($"line {n[at].Line}: {name} must be Host=... (a connection string of the {service} service)");
    }
    foreach (var i in Enumerable.Range(0, n.Count).Where(i => n[i].Key == name))
        if (n[n[i].Parent].Key != "env" || !runners.Contains(n[n[i].Parent].Parent))
            f.Add($"line {n[i].Line}: {name} must be set only on the env of the Integration test step that runs the "
                + "Postgres classes (the whole project, or the part that selects Postgres and not ConsumerBuild)");
}

// no filter (the whole project), or exactly `!~.ConsumerBuild.` and `~Postgres` joined: the part that runs the classes
// whose name has Postgres in it
bool PostgresPart(string? filter)
{
    if (filter is null) return true;
    var literals = Conjunction(filter);
    return literals is { Count: 2 } && literals.Contains((".ConsumerBuild.", false))
        && literals.Contains(("Postgres", true));
}

void DemoPostgres(List<Node> n, int job, List<string> f)
{
    if (job < 0) f.Add("there is no job `demo-postgres` under `jobs`");
    var steps = Kids(n, Kid(n, job, "steps"));
    var up = Find(n, steps, "-f demo/compose.yaml up -d --wait");
    var demo = Find(n, steps, "grep -qx 'demo ok'");
    if (job >= 0 && up < 0) f.Add("job demo-postgres has no step running `-f demo/compose.yaml up -d --wait`");
    if (job >= 0 && demo < 0) f.Add("job demo-postgres no longer checks `grep -qx 'demo ok'`");
    if (job >= 0) DemoOutput(n, steps, "demo-postgres", f);
}

void DemoSqlite(List<Node> n, int job, List<string> f)
{
    if (job < 0) f.Add("there is no job `demo-sqlite` under `jobs`");
    else DemoOutput(n, Kids(n, Kid(n, job, "steps")), "demo-sqlite", f);
}

void DemoOutput(List<Node> n, List<int> steps, string job, List<string> f)
{
    var output = Find(n, steps, OutputCheck);
    if (output < 0) f.Add($"job {job} has no step running `{OutputCheck}`");
    else if (output <= Find(n, steps, "grep -qx 'demo ok'"))
        f.Add($"job {job}: the step `{OutputCheck}` must come after the demo run");
}

// ---- self-test: a passing fixture, one mutated negative per assertion, and positive controls for the reader ----

string FxTest() => """
  test:
    name: 2 test (.NET ${{ matrix.dotnet }})
    needs: static
    runs-on: ubuntu-latest
    timeout-minutes: 30
    strategy:
      fail-fast: false
      matrix:
        include:
          - dotnet: 10.0.x
            roll-forward: Minor
    env:
      DOTNET_ROLL_FORWARD: ${{ matrix.roll-forward }}
    steps:
      - uses: actions/checkout@v7
      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: ${{ matrix.dotnet }}
      - run: dotnet build Neemle.OrmLite.slnx -c Release
      - run: docker compose -f tests/compose.yaml up -d --wait
      - name: Log
        run: >-
          for image in $(docker compose -f tests/compose.yaml config --images); do
          docker image inspect "$image"; done
      - name: Test
        env:
          ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres
        run: >-
          dotnet test Neemle.OrmLite.slnx -c Release --no-build --logger "trx;LogFileName=tests.trx"
          --results-directory TestResults --blame-crash --blame-hang-timeout 10m
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w
      - name: Integration
        env:
          ORMLITE_TEST_POSTGRES: Host=tier
          ORMLITE_TEST_POSTGRES_EXT: Host=ext
          ORMLITE_TEST_POSTGRES_18: Host=eighteen
        run: >-
          dotnet test tests/Integration/I.csproj --no-build
          --logger "trx;LogFileName=tier.trx" --results-directory TestResults --blame-crash --blame-hang-timeout 5m
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tier.trx a --require-postgres b
      - name: Unit
        run: dotnet test U --no-build --logger "trx;LogFileName=unit.trx" --results-directory TestResults
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/unit.trx unit-allow --require-postgres unit-wit
      - name: Harness
        run: dotnet test H --no-build --logger "trx;LogFileName=unit-roslyn14.trx" --results-directory TestResults
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/unit-roslyn14.trx harness-allow --require-postgres harness-wit
      - name: Keep
        if: always()
        uses: actions/upload-artifact@v7
""" + "\n";

// the Integration tier of FxTest in three parts: the filters C, not C and P, not C and not P (a complete partition)
string FxTestParts()
{
    const string one = """
      - name: Integration
        env:
          ORMLITE_TEST_POSTGRES: Host=tier
          ORMLITE_TEST_POSTGRES_EXT: Host=ext
          ORMLITE_TEST_POSTGRES_18: Host=eighteen
        run: >-
          dotnet test tests/Integration/I.csproj --no-build
          --logger "trx;LogFileName=tier.trx" --results-directory TestResults --blame-crash --blame-hang-timeout 5m
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tier.trx a --require-postgres b

""";
    const string servers =
        "          ORMLITE_TEST_POSTGRES_EXT: Host=ext\n          ORMLITE_TEST_POSTGRES_18: Host=eighteen\n";
    string Part(string name, string filter) => $"""
      - name: Integration{name}
        env:
          ORMLITE_TEST_POSTGRES: Host=tier
{(name == "Postgres" ? servers : "")}        run: >-
          dotnet test tests/Integration/I.csproj --no-build --filter "{filter}"
          --logger "trx;LogFileName=integration-{name}.trx" --results-directory TestResults --blame-crash
          --blame-hang-timeout 5m
      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-{name}.trx a --require-postgres b

""";
    var parts = Part("Consumer", "FullyQualifiedName~.ConsumerBuild.")
        + Part("Postgres", "FullyQualifiedName!~.ConsumerBuild.&FullyQualifiedName~Postgres")
        + Part("Rest", "FullyQualifiedName!~.ConsumerBuild.&FullyQualifiedName!~Postgres");
    return FxTest().Replace(one, parts, StringComparison.Ordinal);
}

string FxAot() => """
  aot-smoke:
    name: 3 aot-smoke (.NET ${{ matrix.dotnet }})
    needs: test
    runs-on: ubuntu-latest
    strategy:
      fail-fast: false
      matrix:
        include:
          - dotnet: 10.0.x
            tfm: net10.0
    steps:
      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: ${{ matrix.dotnet }}
      - run: docker compose -f tests/compose.yaml up -d --wait --wait-timeout 120 postgres
      - run: dotnet publish tests/AotSmoke -p:AotSmokeTfm=${{ matrix.tfm }}
""" + "\n";

string FxCompose() => """
name: orm-lite-tests
services:
  postgres:
    image: ${ORMLITE_TEST_PG_IMAGE:-neemle/pg.lite:19}
    environment:
      POSTGRES_HOST_AUTH_METHOD: trust
    ports:
      - "127.0.0.1:${ORMLITE_TEST_PG_PORT:-55433}:5432"
    tmpfs:
      - ${ORMLITE_TEST_PG_TMPFS:-/var/lib/postgresql/data:uid=70,gid=70,mode=0700}
    healthcheck:
      test: ["CMD", "/usr/local/pgsql/bin/postgres", "--healthcheck"]
  postgres-ext:
    image: ${ORMLITE_TEST_PG_EXT_IMAGE:-postgres:19-alpine}
    environment:
      POSTGRES_HOST_AUTH_METHOD: trust
    ports:
      - "127.0.0.1:${ORMLITE_TEST_PG_EXT_PORT:-55434}:5432"
    tmpfs:
      - /var/lib/postgresql
    healthcheck:
      test: ["CMD", "pg_isready", "-h", "127.0.0.1", "-U", "postgres"]
  postgres-18:
    image: ${ORMLITE_TEST_PG_18_IMAGE:-postgres:18-alpine}
    environment:
      POSTGRES_HOST_AUTH_METHOD: trust
    ports:
      - "127.0.0.1:${ORMLITE_TEST_PG_18_PORT:-55435}:5432"
    tmpfs:
      - /var/lib/postgresql
    healthcheck:
      test: ["CMD", "pg_isready", "-h", "127.0.0.1", "-U", "postgres"]
""" + "\n";

string FxDemoCompose() => """
name: orm-lite-demo
services:
  postgres:
    image: neemle/pg.lite:19
    environment:
      POSTGRES_HOST_AUTH_METHOD: trust
    ports:
      - "127.0.0.1:55432:5432"
    tmpfs:
      - /var/lib/postgresql/data:uid=70,gid=70,mode=0700
    healthcheck:
      test: ["CMD", "/usr/local/pgsql/bin/postgres", "--healthcheck"]
""" + "\n";

string Good() => """
name: ci
on:
  push:
  pull_request:
permissions:
  contents: read
env:
  DOTNET_NOLOGO: "1"
jobs:
""" + "\n" + FxTest() + FxAot() + """
  demo-sqlite:
    runs-on: ubuntu-latest
    steps:
      - run: |
          dotnet run --project demo | tee demo.log
          grep -qx 'demo ok' demo.log
      - run: dotnet run scripts/CapabilityCheck.cs -- output demo.log
  demo-postgres:
    runs-on: ubuntu-latest
    steps:
      - run: docker compose -f demo/compose.yaml up -d --wait
      - run: |
          dotnet run --project demo | tee demo.log
          grep -qx 'demo ok' demo.log
      - run: dotnet run scripts/CapabilityCheck.cs -- output demo.log
""" + "\n";

string Apply(string part, string op, string a, string b)
{
    var lines = part.Split('\n').ToList();
    var at = lines.FindIndex(l => l.Contains(a, StringComparison.Ordinal));
    if (op == "sub") return part.Replace(a, b, StringComparison.Ordinal);
    if (at < 0) return part;
    if (op == "drop") return string.Join('\n', lines.Where(l => !l.Contains(a, StringComparison.Ordinal)));
    if (op == "ins") lines.Insert(at + 1, b);
    if (op == "cut") lines.RemoveRange(at, lines.FindIndex(at + 1, l => l.Contains(b, StringComparison.Ordinal)) - at);
    if (op == "before")
    {
        var moved = lines[at];
        lines.RemoveAt(at);
        lines.Insert(lines.FindIndex(l => l.Contains(b, StringComparison.Ordinal)), moved);
    }
    return string.Join('\n', lines);
}

string Mutate(string text, Case c)
{
    var demo = c.Kind.EndsWith("@demo", StringComparison.Ordinal);
    var cut = demo ? text.IndexOf("  demo-postgres:", StringComparison.Ordinal) : 0;
    return text[..cut] + Apply(text[cut..], demo ? c.Kind[..^5] : c.Kind, c.A, c.B);
}

string GoodParts() => Good().Replace(FxTest(), FxTestParts(), StringComparison.Ordinal);

(string Workflow, string Compose, string Demo) Fixtures(Case c)
{
    var kind = c.Kind;
    if (kind.EndsWith("@parts", StringComparison.Ordinal))
        return (Apply(GoodParts(), kind[..^6], c.A, c.B), FxCompose(), FxDemoCompose());
    if (kind.EndsWith("@compose", StringComparison.Ordinal))
        return (Good(), Apply(FxCompose(), kind[..^8], c.A, c.B), FxDemoCompose());
    if (kind.EndsWith("@dcompose", StringComparison.Ordinal))
        return (Good(), FxCompose(), Apply(FxDemoCompose(), kind[..^9], c.A, c.B));
    return (Mutate(Good(), c), FxCompose(), FxDemoCompose());
}

bool Holds(Case c)
{
    var (workflow, compose, demo) = Fixtures(c);
    var fails = Judge(workflow, compose, demo);
    var baseline = c.Kind.EndsWith("@parts", StringComparison.Ordinal) ? GoodParts() : Good();
    var changed = (workflow, compose, demo) != (baseline, FxCompose(), FxDemoCompose());
    var ok = changed && (c.Expect.Length == 0 ? fails.Count == 0 : fails.Any(m => m.Contains(c.Expect)));
    if (!ok)
        Console.Error.WriteLine($"SELF-TEST FAIL: {c.Name}: expected `{c.Expect}`, applied: {changed}, got: "
            + (fails.Count == 0 ? "none" : string.Join(" | ", fails)));
    return ok;
}

// The connection variables of the two further servers are independent: dropping one is refused by name and the refusal
// does not name the other (a rule that read both names as one would pass the first and hide the second).
bool Independent()
{
    var ok = true;
    foreach (var (dropped, kept) in new[] { ("ORMLITE_TEST_POSTGRES_EXT", "ORMLITE_TEST_POSTGRES_18"),
        ("ORMLITE_TEST_POSTGRES_18", "ORMLITE_TEST_POSTGRES_EXT") })
    {
        var fails = Judge(Apply(Good(), "drop", dropped, ""), FxCompose(), FxDemoCompose());
        if (fails.Any(m => m.Contains(dropped + " is not set")) && !fails.Any(m => m.Contains(kept))) continue;
        Console.Error.WriteLine($"SELF-TEST FAIL: dropping {dropped} must be refused by its own name only, got: "
            + (fails.Count == 0 ? "none" : string.Join(" | ", fails)));
        ok = false;
    }
    return ok;
}

int SelfTest()
{
    var good = Judge(Good(), FxCompose(), FxDemoCompose());
    if (good.Count > 0) Console.Error.WriteLine("SELF-TEST FAIL: the fixture is refused: " + string.Join(" | ", good));
    var parts = Judge(GoodParts(), FxCompose(), FxDemoCompose());
    if (parts.Count > 0)
        Console.Error.WriteLine("SELF-TEST FAIL: the three-part fixture is refused: " + string.Join(" | ", parts));
    var cases = ServiceCases().Concat(StepCases()).Concat(TierCases()).Concat(PartCases()).Concat(PostureCases())
        .Concat(ReaderCases()).ToList();
    var duplicates = cases.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => g.Key.Name).ToList();
    foreach (var name in duplicates) Console.Error.WriteLine("SELF-TEST FAIL: a row is written twice: `" + name + "`");
    var failed = cases.Count(c => !Holds(c)) + (good.Count > 0 ? 1 : 0) + (parts.Count > 0 ? 1 : 0)
        + (Independent() ? 0 : 1) + duplicates.Count;
    Console.WriteLine("self-test: 1 passing fixture and " + cases.Count + " mutated cases, " + failed + " failed");
    return failed == 0 ? 0 : 1;
}

// a case is name ~ operation ~ operand a ~ operand b ~ expected failure. The operations: sub (replace a by b), drop
// (remove the lines with a), ins (add the line b after the line with a), cut (remove from the line with a up to the
// line with b) and before (move the line with a before the line with b); @demo limits one to the demo-postgres job,
// @compose applies it to the tests compose fixture and @dcompose to the demo compose fixture.
List<Case> Cases(string table) =>
    Rows(table).Select(l => l.Split('~')).Select(p => (p[0], p[1], Unescape(p[2]), Unescape(p[3]), p[4])).ToList();

// the rows of a table: one per line, and a line that ends in a backslash continues on the next line (its leading
// blanks dropped), so a row that would pass 120 columns can be broken before a `~`
List<string> Rows(string table)
{
    var rows = new List<string>();
    foreach (var line in table.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        if (rows.Count > 0 && rows[^1].EndsWith('\\')) rows[^1] = rows[^1][..^1] + line.TrimStart();
        else rows.Add(line);
    return rows;
}

string Unescape(string text) => text.Replace("\\n", "\n").Replace("\\t", "\t").Replace("{T}", "~");

List<Case> ServiceCases() => Cases("""
    no compose step~drop~-f tests/compose.yaml up~~has no step running `-f tests/compose.yaml up -d --wait`
    compose step after the build~before~-f tests/compose.yaml up~dotnet build~must come after `dotnet build`
    compose image with a patch~sub@compose~pg.lite:19~pg.lite:19.1~is not ${ORMLITE_TEST_PG_IMAGE:-neemle
    compose image latest~sub@compose~pg.lite:19~pg.lite:latest~is not ${ORMLITE_TEST_PG_IMAGE:-neemle
    compose image back to postgres~sub@compose~neemle/pg.lite:19~postgres:18-alpine~is not ${ORMLITE_TEST_PG_IMAGE
    compose health check in shell form~sub@compose~["CMD",~["CMD-SHELL",~exec form of postgres --healthcheck
    compose health check without the flag~sub@compose~--healthcheck~--version~exec form of postgres --healthcheck
    compose port on every interface~sub@compose~"127.0.0.1:~"0.0.0.0:~every port on 127.0.0.1 only
    a second compose port on every interface~ins@compose~"127.0.0.1:~      - "0.0.0.0:9:9"~every port on 127.0.0.1
    compose with host networking~ins@compose~    image: ${ORMLITE~    network_mode: host~must not set network_mode
    image env on the compose step~ins~compose.yaml up~        env:\n          ORMLITE_TEST_PG_IMAGE: x~must not be set
    compose without tmpfs~sub@compose~tmpfs:~volumes:~keeps its data in no tmpfs
    compose without a postgres service~sub@compose~  postgres:~  other:~tests/compose.yaml has no services.postgres
    demo compose image with a patch~sub@dcompose~pg.lite:19~pg.lite:19.1~demo/compose.yaml image
    demo compose image latest~sub@dcompose~pg.lite:19~pg.lite:latest~is not neemle/pg.lite:<major>
    demo compose health check in shell form~sub@dcompose~["CMD",~["CMD-SHELL",~demo/compose.yaml health check
    demo compose port on every interface~sub@dcompose~"127.0.0.1:~"0.0.0.0:~demo/compose.yaml does not publish
    demo compose with host networking~ins@dcompose~    image: neemle~    network_mode: host~demo/compose.yaml must not
    demo compose without tmpfs~sub@dcompose~tmpfs:~volumes:~demo/compose.yaml keeps its data in no tmpfs
    demo without its compose step~drop@demo~-f demo/compose.yaml up~~job demo-postgres has no step running
    demo without its check~drop@demo~grep -qx~~no longer checks
    no demo job~sub~  demo-postgres:~  demo-pg:~there is no job `demo-postgres`
    demo without its output check~drop@demo~CapabilityCheck.cs -- output~~job demo-postgres has no step running
    demo output check before the demo run~before@demo~CapabilityCheck.cs -- output~- run: docker compose~job \
    demo-postgres: the step
    sqlite demo without its output check~sub~      - run: dotnet run scripts/CapabilityCheck.cs -- output \
    demo.log\n  demo-postgres:~  demo-postgres:~job demo-sqlite has no step running
    no sqlite demo job~sub~  demo-sqlite:~  demo-lite:~there is no job `demo-sqlite`
    no test job~sub~  test:~  tests:~there is no job `test`
    ext compose image with a patch~sub@compose~postgres:19-alpine~postgres:19.1-alpine~postgres-ext image
    ext compose image with a minor~sub@compose~postgres:19-alpine~postgres:19.0-alpine~postgres-ext image
    ext compose image latest~sub@compose~postgres:19-alpine~postgres:latest~postgres-ext image
    ext compose image not alpine~sub@compose~postgres:19-alpine~postgres:19~postgres-ext image
    ext compose image as a digest~sub@compose~postgres:19-alpine~postgres@sha256:0123456789~postgres-ext image
    ext compose image is the pg.lite image~sub@compose~postgres:19-alpine~neemle/pg.lite:19~postgres-ext image
    ext compose health check in shell form~sub@compose~["CMD", "pg_isready"~["CMD-SHELL", "pg_isready"\
        ~postgres-ext health check
    ext compose health check without the TCP host~sub@compose~"-h", "127.0.0.1", ~~postgres-ext health check
    ext compose health check without pg_isready~sub@compose~"pg_isready", ~~postgres-ext health check
    ext compose port on every interface~sub@compose~"127.0.0.1:${ORMLITE_TEST_PG_EXT_PORT\
        ~"0.0.0.0:${ORMLITE_TEST_PG_EXT_PORT~postgres-ext does not publish
    a second ext compose port on every interface~ins@compose~ORMLITE_TEST_PG_EXT_PORT:-~      - "0.0.0.0:9:9"\
        ~postgres-ext does not publish
    ext compose with host networking~ins@compose~    image: ${ORMLITE_TEST_PG_EXT_IMAGE~    network_mode: host\
        ~postgres-ext must not set network_mode
    ext compose tmpfs under the data directory~sub@compose~      - /var/lib/postgresql\n\
        ~      - /var/lib/postgresql/data\n~postgres-ext has no tmpfs
    ext compose without tmpfs~sub@compose~    tmpfs:\n      - /var/lib/postgresql\n~~postgres-ext has no tmpfs
    ext compose with a volumes key~ins@compose~    image: ${ORMLITE_TEST_PG_EXT_IMAGE\
        ~    volumes:\n      - pgdata:/var/lib/postgresql~postgres-ext declares volumes
    ext compose without the service~sub@compose~  postgres-ext:~  other-ext:~has no postgres-ext service
    18 compose image with a patch~sub@compose~postgres:18-alpine~postgres:18.7-alpine~postgres-18 image
    18 compose image with a minor~sub@compose~postgres:18-alpine~postgres:18.0-alpine~postgres-18 image
    18 compose image latest~sub@compose~postgres:18-alpine~postgres:latest~postgres-18 image
    18 compose image not alpine~sub@compose~postgres:18-alpine~postgres:18~postgres-18 image
    18 compose image as a digest~sub@compose~postgres:18-alpine~postgres@sha256:0123456789~postgres-18 image
    18 compose image is the pg.lite image~sub@compose~postgres:18-alpine~neemle/pg.lite:19~postgres-18 image
    18 compose image without the variable~sub@compose~${ORMLITE_TEST_PG_18_IMAGE:-postgres:18-alpine}\
        ~postgres:18-alpine~postgres-18 image
    18 compose health check in shell form~sub@compose~PG_18_PORT:-55435}:5432"\n    tmpfs:\n      - /var/lib/postgresql\
        \n    healthcheck:\n      test: ["CMD", "pg_isready", "-h", "127.0.0.1"~PG_18_PORT:-55435}:5432"\n    tmpfs:\
        \n      - /var/lib/postgresql\n    healthcheck:\n      test: ["CMD-SHELL", "pg_isready", "-h", "127.0.0.1"\
        ~postgres-18 health check
    18 compose health check without the TCP host~sub@compose~PG_18_PORT:-55435}:5432"\n    tmpfs:\
        \n      - /var/lib/postgresql\n    healthcheck:\n      test: ["CMD", "pg_isready", "-h", "127.0.0.1"\
        ~PG_18_PORT:-55435}:5432"\n    tmpfs:\n      - /var/lib/postgresql\n    healthcheck:\
        \n      test: ["CMD", "pg_isready"~postgres-18 health check
    18 compose health check without pg_isready~sub@compose~PG_18_PORT:-55435}:5432"\n    tmpfs:\
        \n      - /var/lib/postgresql\n    healthcheck:\n      test: ["CMD", "pg_isready", "-h", "127.0.0.1"\
        ~PG_18_PORT:-55435}:5432"\n    tmpfs:\n      - /var/lib/postgresql\n    healthcheck:\
        \n      test: ["CMD", "-h", "127.0.0.1"~postgres-18 health check
    18 compose port on every interface~sub@compose~"127.0.0.1:${ORMLITE_TEST_PG_18_PORT\
        ~"0.0.0.0:${ORMLITE_TEST_PG_18_PORT~postgres-18 does not publish
    a second 18 compose port on every interface~ins@compose~ORMLITE_TEST_PG_18_PORT:-~      - "0.0.0.0:9:9"\
        ~postgres-18 does not publish
    18 compose with host networking~ins@compose~    image: ${ORMLITE_TEST_PG_18_IMAGE~    network_mode: host\
        ~postgres-18 must not set network_mode
    18 compose tmpfs under the data directory~sub@compose~PG_18_PORT:-55435}:5432"\n    tmpfs:\
        \n      - /var/lib/postgresql\n~PG_18_PORT:-55435}:5432"\n    tmpfs:\n      - /var/lib/postgresql/data\n\
        ~postgres-18 has no tmpfs
    18 compose without tmpfs~sub@compose~PG_18_PORT:-55435}:5432"\n    tmpfs:\n      - /var/lib/postgresql\n\
        ~PG_18_PORT:-55435}:5432"\n~postgres-18 has no tmpfs
    18 compose with a volumes key~ins@compose~    image: ${ORMLITE_TEST_PG_18_IMAGE\
        ~    volumes:\n      - pgdata:/var/lib/postgresql~postgres-18 declares volumes
    18 compose without the service~sub@compose~  postgres-18:~  other-18:~has no postgres-18 service
    ext compose without the trust variable~sub@compose~19-alpine}\n    environment:\n      \
        POSTGRES_HOST_AUTH_METHOD: trust\n\
        ~19-alpine}\n~postgres-ext has no `POSTGRES_HOST_AUTH_METHOD: trust`
    ext compose with another authentication method~sub@compose~19-alpine}\n    environment:\n      \
        POSTGRES_HOST_AUTH_METHOD: trust~19-alpine}\n    environment:\n      POSTGRES_HOST_AUTH_METHOD: md5\
        ~postgres-ext has no `POSTGRES_HOST_AUTH_METHOD: trust`
    ext compose with trust and one more variable~sub@compose~19-alpine}\n    environment:\n\
        ~19-alpine}\n    environment:\n      POSTGRES_DB: x\n~
    18 compose without the trust variable~sub@compose~18-alpine}\n    environment:\n      \
        POSTGRES_HOST_AUTH_METHOD: trust\n\
        ~18-alpine}\n~postgres-18 has no `POSTGRES_HOST_AUTH_METHOD: trust`
    18 compose with another authentication method~sub@compose~18-alpine}\n    environment:\n      \
        POSTGRES_HOST_AUTH_METHOD: trust~18-alpine}\n    environment:\n      POSTGRES_HOST_AUTH_METHOD: md5\
        ~postgres-18 has no `POSTGRES_HOST_AUTH_METHOD: trust`
    """);

List<Case> StepCases() => Cases("""
    variable removed~drop~ORMLITE_TEST_POSTGRES~~does not set ORMLITE_TEST_POSTGRES
    variable blank~sub~Host=127.0.0.1;Port=55433;Username=postgres~""~non-blank
    variable at job level~ins~    timeout-minutes: 30~    env:\n      ORMLITE_TEST_POSTGRES: Host=a~belongs on the env
    variable on an Integration step that runs another project~sub~tests/Integration/I.csproj~tests/Other/I.csproj~belongs on the env
    variable on the demo job~ins@demo~  demo-postgres:~    env:\n      ORMLITE_TEST_POSTGRES: Host=a~belongs on the env
    variable on the Unit tier step~ins~--require-postgres w~      - name: Unit\n        env:\n          ORMLITE_TEST_POSTGRES: Host=a\n        run: dotnet test tests/Unit/U.csproj~belongs on the env
    variable on a step that runs no test~ins~--require-postgres w~        env:\n          ORMLITE_TEST_POSTGRES: Host=a~belongs on the env
    """ + "\n" +
    "variable on the compose step that runs no test~ins~-f tests/compose.yaml up -d --wait~" +
    @"        env:\n          ORMLITE_TEST_POSTGRES: Host=a~belongs on the env" + "\n" + """
    ext variable removed from the whole-project step~drop~ORMLITE_TEST_POSTGRES_EXT~\
        ~ORMLITE_TEST_POSTGRES_EXT is not set
    ext variable blank~sub~ORMLITE_TEST_POSTGRES_EXT: Host=ext~ORMLITE_TEST_POSTGRES_EXT: ""\
        ~ORMLITE_TEST_POSTGRES_EXT must be Host=
    ext variable that is no connection string~sub~Host=ext~ext~ORMLITE_TEST_POSTGRES_EXT must be Host=
    ext variable at job level~ins~    timeout-minutes: 30~    env:\n      ORMLITE_TEST_POSTGRES_EXT: Host=a\
        ~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable at the top of the workflow~ins~  DOTNET_NOLOGO: "1"~  ORMLITE_TEST_POSTGRES_EXT: Host=a\
        ~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable on the main test step~ins~Port=55433;Username=postgres~          ORMLITE_TEST_POSTGRES_EXT: Host=a\
        ~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable on the Unit tier step~ins~--require-postgres w\
        ~      - name: Unit\n        env:\n          ORMLITE_TEST_POSTGRES_EXT: Host=a\n        run: dotnet test U\
        ~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable on a step that runs no test~ins~--require-postgres w\
        ~        env:\n          ORMLITE_TEST_POSTGRES_EXT: Host=a~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable on an Integration step of another project~sub~tests/Integration/I.csproj~tests/Other/I.csproj\
        ~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable on the demo job~ins@demo~  demo-postgres:~    env:\n      ORMLITE_TEST_POSTGRES_EXT: Host=a\
        ~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable on the aot job~ins~dotnet publish tests/AotSmoke\
        ~        env:\n          ORMLITE_TEST_POSTGRES_EXT: Host=a~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable twice on one step~ins~ORMLITE_TEST_POSTGRES_EXT: Host=ext\
        ~          ORMLITE_TEST_POSTGRES_EXT: Host=ext2~ORMLITE_TEST_POSTGRES_EXT` appears twice
    ext variable as a stray key of a child of the Integration test step~ins~- name: Integration\
        ~        with:\n          ORMLITE_TEST_POSTGRES_EXT: Host=a~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable on two Integration steps that run Postgres, both set~ins~\
        check TestResults/tier.trx a --require-postgres b~      - name: Integration2\n        env:\n          \
        ORMLITE_TEST_POSTGRES: Host=tier\n          ORMLITE_TEST_POSTGRES_EXT: Host=ext\n          \
        ORMLITE_TEST_POSTGRES_18: Host=eighteen\n        run: >-\n          \
        dotnet test tests/Integration/I.csproj --no-build --logger "trx;LogFileName=tier2.trx" \
        --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      \
        - run: dotnet run scripts/SkipGate.cs -- check TestResults/tier2.trx a --require-postgres b~
    ext variable missing on the second of two Integration steps that run Postgres~ins~\
        check TestResults/tier.trx a --require-postgres b~      - name: Integration2\n        env:\n          \
        ORMLITE_TEST_POSTGRES: Host=tier\n        run: >-\n          \
        dotnet test tests/Integration/I.csproj --no-build --logger "trx;LogFileName=tier2.trx" \
        --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      \
        - run: dotnet run scripts/SkipGate.cs -- check TestResults/tier2.trx a --require-postgres b\
        ~ORMLITE_TEST_POSTGRES_EXT is not set
    18 variable removed from the whole-project step~drop~ORMLITE_TEST_POSTGRES_18~\
        ~ORMLITE_TEST_POSTGRES_18 is not set
    18 variable blank~sub~ORMLITE_TEST_POSTGRES_18: Host=eighteen~ORMLITE_TEST_POSTGRES_18: ""\
        ~ORMLITE_TEST_POSTGRES_18 must be Host=
    18 variable that is no connection string~sub~Host=eighteen~eighteen~ORMLITE_TEST_POSTGRES_18 must be Host=
    18 variable at job level~ins~    timeout-minutes: 30~    env:\n      ORMLITE_TEST_POSTGRES_18: Host=a\
        ~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable at the top of the workflow~ins~  DOTNET_NOLOGO: "1"~  ORMLITE_TEST_POSTGRES_18: Host=a\
        ~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable on the main test step~ins~Port=55433;Username=postgres~          ORMLITE_TEST_POSTGRES_18: Host=a\
        ~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable on the Unit tier step~ins~--require-postgres w\
        ~      - name: Unit\n        env:\n          ORMLITE_TEST_POSTGRES_18: Host=a\n        run: dotnet test U\
        ~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable on a step that runs no test~ins~--require-postgres w\
        ~        env:\n          ORMLITE_TEST_POSTGRES_18: Host=a~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable on an Integration step of another project~sub~tests/Integration/I.csproj~tests/Other/I.csproj\
        ~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable on the demo job~ins@demo~  demo-postgres:~    env:\n      ORMLITE_TEST_POSTGRES_18: Host=a\
        ~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable on the aot job~ins~dotnet publish tests/AotSmoke\
        ~        env:\n          ORMLITE_TEST_POSTGRES_18: Host=a~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable twice on one step~ins~ORMLITE_TEST_POSTGRES_18: Host=eighteen\
        ~          ORMLITE_TEST_POSTGRES_18: Host=e2~ORMLITE_TEST_POSTGRES_18` appears twice
    18 variable as a stray key of a child of the Integration test step~ins~- name: Integration\
        ~        with:\n          ORMLITE_TEST_POSTGRES_18: Host=a~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable on two Integration steps that run Postgres, both set~ins~\
        check TestResults/tier.trx a --require-postgres b~      - name: Integration2\n        env:\n          \
        ORMLITE_TEST_POSTGRES: Host=tier\n          ORMLITE_TEST_POSTGRES_EXT: Host=ext\n          \
        ORMLITE_TEST_POSTGRES_18: Host=eighteen\n        run: >-\n          \
        dotnet test tests/Integration/I.csproj --no-build --logger "trx;LogFileName=tier2.trx" \
        --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      \
        - run: dotnet run scripts/SkipGate.cs -- check TestResults/tier2.trx a --require-postgres b~
    18 variable missing on the second of two Integration steps that run Postgres~ins~\
        check TestResults/tier.trx a --require-postgres b~      - name: Integration2\n        env:\n          \
        ORMLITE_TEST_POSTGRES: Host=tier\n          ORMLITE_TEST_POSTGRES_EXT: Host=ext\n        run: >-\n          \
        dotnet test tests/Integration/I.csproj --no-build --logger "trx;LogFileName=tier2.trx" \
        --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      \
        - run: dotnet run scripts/SkipGate.cs -- check TestResults/tier2.trx a --require-postgres b\
        ~ORMLITE_TEST_POSTGRES_18 is not set
    no step logs the images of tests/compose.yaml~drop~config --images~~has no step logging the images
    the image log without the inspect~sub~docker image inspect~docker image ls~has no step logging the images
    the image log before the compose step~sub~      - run: docker compose -f tests/compose.yaml up -d --wait\n      \
        - name: Log\n        run: >-\n          \
        for image in $(docker compose -f tests/compose.yaml config --images); do\n          \
        docker image inspect "$image"; done\n\
        ~      - name: Log\n        run: >-\n          \
        for image in $(docker compose -f tests/compose.yaml config --images); do\n          \
        docker image inspect "$image"; done\n      - run: docker compose -f tests/compose.yaml up -d --wait\n\
        ~must come after the compose step
    the image log names a service~sub~config --images)~config --images postgres)~must not name a service
    a test step before the compose step is not the main test step~ins~dotnet build~      - name: Early\n        \
        run: dotnet test E --no-build --logger "trx;LogFileName=e.trx"~
    the variable on a test step before the compose step~ins~dotnet build~      - name: Early\n        env:\n          \
        ORMLITE_TEST_POSTGRES: Host=a\n        run: dotnet test E~belongs on the env
    an if on a test step before the compose step~ins~dotnet build~      - name: Early\n        if: false\n        \
        run: dotnet test E~a step has `if: false`
    the image log after the first test step~sub~      - name: Log\n        run: >-\n          \
        for image in $(docker compose -f tests/compose.yaml config --images); do\n          \
        docker image inspect "$image"; done\n      - name: Test\n        env:\n          \
        ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres\n        run: >-\n          \
        dotnet test Neemle.OrmLite.slnx -c Release --no-build --logger "trx;LogFileName=tests.trx"\n          \
        --results-directory TestResults --blame-crash --blame-hang-timeout 10m\n\
        ~      - name: Test\n        env:\n          \
        ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres\n        run: >-\n          \
        dotnet test Neemle.OrmLite.slnx -c Release --no-build --logger "trx;LogFileName=tests.trx"\n          \
        --results-directory TestResults --blame-crash --blame-hang-timeout 10m\n      \
        - name: Log\n        run: >-\n          \
        for image in $(docker compose -f tests/compose.yaml config --images); do\n          \
        docker image inspect "$image"; done\n\
        ~must come before the first `dotnet test`
    the image log names a service in a second listing~sub~docker image inspect "$image"; done\
        ~docker image inspect "$image"; done; docker compose -f tests/compose.yaml config --images postgres-ext\
        ~must not name a service
    the image log is one step with the first test~ins~docker image inspect "$image"; done\
        ~          dotnet test Neemle.OrmLite.slnx~must be a step of its own
    the image log assigns the listing to a variable~sub~\
        for image in $(docker compose -f tests/compose.yaml config --images); do\
        ~images=$(docker compose -f tests/compose.yaml config --images); for image in $images; do~
    the image log pipes the listing to a loop~sub~\
        for image in $(docker compose -f tests/compose.yaml config --images); do\
        ~docker compose -f tests/compose.yaml config --images | while read image; do~
    an if on the image log step~ins~- name: Log~        if: always()~a step has `if: always()`
    the aot compose step names no service~sub~--wait-timeout 120 postgres~--wait-timeout 120\
        ~must name only the service `postgres`
    the aot compose step names the second server too~sub~120 postgres~120 postgres postgres-ext\
        ~must name only the service `postgres`
    the aot compose step names only the second server~sub~120 postgres~120 postgres-ext\
        ~must name only the service `postgres`
    the aot compose step names the second server before the first~sub~120 postgres~120 postgres-ext postgres\
        ~job aot-smoke must not mention postgres-ext
    the aot compose step has a flag after the service~sub~120 postgres~120 postgres --quiet-pull\
        ~must name only the service `postgres`
    the aot job starts the second server in a step of its own~ins~-p:AotSmokeTfm\
        ~      - run: docker compose -f tests/compose.yaml start postgres-ext\
        ~job aot-smoke must not mention postgres-ext
    the aot compose step names the third server too~sub~120 postgres~120 postgres postgres-18\
        ~must name only the service `postgres`
    the aot compose step names only the third server~sub~120 postgres~120 postgres-18\
        ~must name only the service `postgres`
    the aot compose step names the third server before the first~sub~120 postgres~120 postgres-18 postgres\
        ~job aot-smoke must not mention postgres-18
    the aot job starts the third server in a step of its own~ins~-p:AotSmokeTfm\
        ~      - run: docker compose -f tests/compose.yaml start postgres-18\
        ~job aot-smoke must not mention postgres-18
    the aot job has no compose step~drop~--wait-timeout 120~~job aot-smoke has no step running
    no aot job~sub~  aot-smoke:~  aot:~there is no job `aot-smoke`
    the test compose step starts the first server only~sub~tests/compose.yaml up -d --wait\n\
        ~tests/compose.yaml up -d --wait --wait-timeout 120 postgres\n~must start every service
    the test compose step starts the first two servers only~sub~tests/compose.yaml up -d --wait\n\
        ~tests/compose.yaml up -d --wait postgres postgres-ext\n~must start every service
    the test compose step starts the second and third server only~sub~tests/compose.yaml up -d --wait\n\
        ~tests/compose.yaml up -d --wait postgres-ext postgres-18\n~must start every service
    the test compose step names all three servers~sub~tests/compose.yaml up -d --wait\n\
        ~tests/compose.yaml up -d --wait postgres postgres-ext postgres-18\n~
    no logger~sub~ --logger "trx;LogFileName=tests.trx"~~lacks `trx;LogFileName=tests.trx`
    another log file name~sub~LogFileName=tests.trx~LogFileName=other.trx~lacks `trx;LogFileName=tests.trx`
    no blame-crash~sub~ --blame-crash~~lacks `--blame-crash`
    a filter~sub~--no-build~--no-build --filter X~must not use --filter
    no --no-build~sub~--no-build~~lacks `--no-build`
    continue-on-error on the test step~ins~- name: Test~        continue-on-error: true~continue-on-error
    continue-on-error on the job~ins~    timeout-minutes: 30~    continue-on-error: true~continue-on-error
    continue-on-error on the gate~ins~--require-postgres w~        continue-on-error: true~continue-on-error
    no gate step~drop~SkipGate.cs -- check~~no step running `SkipGate.cs -- check`
    no test step~sub~dotnet test ~dotnet echo ~no step running `dotnet test`
    gate before the test~before~SkipGate.cs -- check~- name: Test~must come after `dotnet test`
    no build step~sub~dotnet build~dotnet restore~no step running `dotnet build`
    if on the test step~ins~- name: Test~        if: always()~a step has `if: always()`
    if on the gate step~ins~--require-postgres w~        if: always()~a step has `if: always()`
    gate without the witness list~sub~ --require-postgres w~~lacks `--require-postgres`
    gate on another TRX~sub~check TestResults/tests.trx~check out/tests.trx~lacks `check TestResults
    gate without the allow-list~sub~tests/skip-allowlist.txt~x.txt~lacks `tests/skip-allowlist.txt`
    the gate ends in or true~sub~--require-postgres w~--require-postgres w || true~hides its exit code with `|`
    the test step ends in or true~sub~--blame-hang-timeout 10m~--blame-hang-timeout 10m || true~hides its exit code with `|`
    the test step is piped to tee~sub~--blame-hang-timeout 10m~--blame-hang-timeout 10m | tee log.txt~hides its exit code with `|`
    the gate is followed by set +e~sub~--require-postgres w~--require-postgres w; set +e~hides its exit code with `set +e`
    the gate is followed by true~sub~--require-postgres w~--require-postgres w; true~hides its exit code with `; true`
    the test step exits 0~sub~--blame-hang-timeout 10m~--blame-hang-timeout 10m; exit 0~hides its exit code with `exit 0`
    a shell key on the gate step~ins~check TestResults/tests.trx~        shell: bash~has a `shell:` key
    a shell key on a step that runs no test is fine~ins~-f tests/compose.yaml up -d --wait~        shell: bash~
    a shell key on the coverage report step~ins~check TestResults/unit.trx\
        ~      - run: dotnet run scripts/CoverageGate.cs -- check unit.cobertura.xml --mode report\n        shell: cat\
        ~has a `shell:` key
    a decoy before the real gate, which lacks the witness list~sub~      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w~      - run: echo "dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w"\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt~mentions `SkipGate.cs -- check` without running it
    a decoy before the real gate, which is switched off~sub~      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w~      - run: echo "dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w"\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w\n        if: false~a step has `if: false`
    a decoy after the real gate~ins~      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w~      - run: echo "dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w"~mentions `SkipGate.cs -- check` without running it
    a decoy in place of the real gate~sub~      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w~      - run: echo "dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w"~the gate step lacks `check TestResults/tests.trx`
    a gate that is only an argument of another command~sub~      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w~      - run: echo x && dotnet run scripts/SkipGate.cs -- check TestResults/tests.trx tests/skip-allowlist.txt --require-postgres w~the gate step lacks `check TestResults/tests.trx`
    """);

List<Case> TierCases() => Cases("""
    tier without its gate~drop~check TestResults/tier.trx~~has no gate step checking its own TRX
    tier gate without the witness list~sub~ --require-postgres b~~has no gate step checking its own TRX
    tier writes the main TRX~sub~LogFileName=tier.trx~LogFileName=tests.trx~has no gate step checking
    a decoy in place of the tier gate~sub~      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tier.trx a --require-postgres b~      - run: echo "dotnet run scripts/SkipGate.cs -- check TestResults/tier.trx a --require-postgres b"~has no gate step checking its own TRX
    a decoy before the tier gate, which lacks the witness list~sub~      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tier.trx a --require-postgres b~      - run: echo "dotnet run scripts/SkipGate.cs -- check TestResults/tier.trx a --require-postgres b"\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/tier.trx a~mentions `SkipGate.cs -- check` without running it
    a tier gate that checks a longer TRX name~sub~check TestResults/tier.trx a --require-postgres b~check TestResults/tier.trx2 a --require-postgres b~has no gate step checking its own TRX
    tier test without a host~sub~Host=tier~""~the tier test step does not set
    tier test without --no-build~sub~dotnet test tests/Integration/I.csproj --no-build~dotnet test tests/Integration/I.csproj~the tier test step lacks `--no-build`
    tier test with a filter~sub~I.csproj --no-build~I.csproj --no-build --filter Y~the tier test step must not use --filter
    tier test without blame-crash~sub~tier.trx" --results-directory TestResults --blame-crash~tier.trx" --results-directory TestResults~the tier test step lacks `--blame-crash`
    variable on a step that runs no test~sub~dotnet test tests/Integration/~dotnet echo tests/Integration/~belongs on the env of the test step
    an image on the tier test step~ins~ORMLITE_TEST_POSTGRES: Host=tier~          ORMLITE_TEST_PG_IMAGE: neemle/pg.lite:18~ORMLITE_TEST_PG_IMAGE must not be set
    an ext image on the tier test step~ins~ORMLITE_TEST_POSTGRES: Host=tier\
        ~          ORMLITE_TEST_PG_EXT_IMAGE: postgres:18-alpine~ORMLITE_TEST_PG_EXT_IMAGE must not be set
    an ext port on the tier test step~ins~ORMLITE_TEST_POSTGRES: Host=tier~          ORMLITE_TEST_PG_EXT_PORT: 55440\
        ~ORMLITE_TEST_PG_EXT_PORT must not be set
    an 18 image on the tier test step~ins~ORMLITE_TEST_POSTGRES: Host=tier\
        ~          ORMLITE_TEST_PG_18_IMAGE: postgres:17-alpine~ORMLITE_TEST_PG_18_IMAGE must not be set
    an 18 port on the tier test step~ins~ORMLITE_TEST_POSTGRES: Host=tier~          ORMLITE_TEST_PG_18_PORT: 55440\
        ~ORMLITE_TEST_PG_18_PORT must not be set
    if false on the tier test step~ins~- name: Integration~        if: false~a step has `if: false`
    an expression false on the tier test step~ins~- name: Integration~        if: ${{ false }}~a step has `if: ${{ false }}`
    if false on the tier gate step~ins~check TestResults/tier.trx~        if: false~a step has `if: false`
    success() on a tier step is the default written out~ins~- name: Integration~        if: success()~
    if false on the unit tier test step~ins~- name: Unit~        if: false~a step has `if: false`
    an expression false on the unit tier test step~ins~- name: Unit~        if: ${{ false }}~a step has `if: ${{ false }}`
    if false on the unit tier gate step~ins~check TestResults/unit.trx~        if: false~a step has `if: false`
    always() on the unit tier gate step~ins~check TestResults/unit.trx~        if: always()~a step has `if: always()`
    success() on the unit tier gate step is the default written out~ins~check TestResults/unit.trx~        if: success()~
    if false on the harness step~ins~- name: Harness~        if: false~a step has `if: false`
    always() on the harness step~ins~- name: Harness~        if: always()~a step has `if: always()`
    if false on the harness gate step~ins~check TestResults/unit-roslyn14.trx~        if: false~a step has `if: false`
    the PostgreSQL variable on the harness step~ins~- name: Harness~        env:\n          ORMLITE_TEST_POSTGRES: Host=a~belongs on the env
    the harness gate hiding its exit code~sub~check TestResults/unit-roslyn14.trx harness-allow~check TestResults/unit-roslyn14.trx harness-allow || true~hides its exit code
    the harness test hiding its exit code~sub~dotnet test H --no-build~dotnet test H --no-build || true~hides its exit code
    """);

// the tier in three parts (@parts): a part that is removed, a filter that leaves a hole or overlaps, a filter that cannot
// be read, a whole-project step beside the parts; the positive controls change one filter and keep the partition
List<Case> PartCases() => Cases("""
    the consumer part removed with its gate~cut@parts~- name: IntegrationConsumer~- name: IntegrationPostgres~complete partition
    the Postgres part removed~cut@parts~- name: IntegrationPostgres~- name: IntegrationRest~complete partition
    the rest part removed~cut@parts~- name: IntegrationRest~- name: Unit~complete partition
    a hole in the third filter~sub@parts~FullyQualifiedName!{T}.ConsumerBuild.&FullyQualifiedName!{T}Postgres~FullyQualifiedName!{T}.ConsumerBuild.&FullyQualifiedName!{T}Postgresx&FullyQualifiedName{T}Sqlite~complete partition
    the third filter overlaps the first~sub@parts~FullyQualifiedName!{T}.ConsumerBuild.&FullyQualifiedName!{T}Postgres~FullyQualifiedName!{T}Postgres~complete partition
    the second filter lost its exclusion~sub@parts~FullyQualifiedName!{T}.ConsumerBuild.&FullyQualifiedName{T}Postgres~FullyQualifiedName{T}Postgres~complete partition
    an or in a filter~sub@parts~&FullyQualifiedName{T}Postgres~|FullyQualifiedName{T}Postgres~complete partition
    a filter on another property~sub@parts~FullyQualifiedName{T}.ConsumerBuild.~Name{T}.ConsumerBuild.~complete partition
    a part without a filter beside the others~sub@parts~--no-build --filter "FullyQualifiedName{T}.ConsumerBuild."~--no-build~whole
    a part without its own TRX gate~drop@parts~check TestResults/integration-Rest.trx~~has no gate step checking its own TRX
    a part without the variable is refused~sub@parts~ORMLITE_TEST_POSTGRES: Host=tier\n        run: >-\n          dotnet test tests/Integration/I.csproj --no-build --filter "FullyQualifiedName!{T}.ConsumerBuild.&FullyQualifiedName!{T}Postgres"~OTHER: x\n        run: >-\n          dotnet test tests/Integration/I.csproj --no-build --filter "FullyQualifiedName!{T}.ConsumerBuild.&FullyQualifiedName!{T}Postgres"~Integration test step does not set ORMLITE_TEST_POSTGRES
    an if on a part~ins@parts~- name: IntegrationPostgres~        if: always()~a step has `if: always()`
    an Integration step without the variable beside the parts~ins@parts~integration-Rest.trx~      - run: dotnet test tests/Integration/I.csproj --no-build~whole
    a gate that ends in or true~sub@parts~integration-Rest.trx a --require-postgres b~integration-Rest.trx a --require-postgres b || true~hides its exit code with `|`
    a part that ends in or true~sub@parts~--blame-hang-timeout 5m\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-Rest.trx~--blame-hang-timeout 5m || true\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-Rest.trx~hides its exit code with `|`
    the filtered Integration zone step beside the parts~ins@parts~check TestResults/integration-Rest.trx a --require-postgres b~      - name: Zone\n        env:\n          TZ: Pacific/Auckland\n          ORMLITE_TEST_POSTGRES: Host=tier\n        run: >-\n          dotnet test tests/Integration/I.csproj --no-build --filter "FullyQualifiedName{T}DataLiteral|FullyQualifiedName{T}LocalZoneInForce"\n          --logger "trx;LogFileName=integration-zone.trx" --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-zone.trx a --require-postgres b~
    the Integration zone step without its TZ is a part that overlaps~ins@parts~check TestResults/integration-Rest.trx a --require-postgres b~      - name: Zone\n        env:\n          ORMLITE_TEST_POSTGRES: Host=tier\n        run: >-\n          dotnet test tests/Integration/I.csproj --no-build --filter "FullyQualifiedName{T}DataLiteral|FullyQualifiedName{T}LocalZoneInForce"\n          --logger "trx;LogFileName=integration-zone.trx" --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-zone.trx a --require-postgres b~complete partition
    a filtered TZ step with another TRX beside the parts~ins@parts~check TestResults/integration-Rest.trx a --require-postgres b~      - name: Zone\n        env:\n          TZ: Pacific/Auckland\n          ORMLITE_TEST_POSTGRES: Host=tier\n        run: >-\n          dotnet test tests/Integration/I.csproj --no-build --filter "FullyQualifiedName{T}DataLiteral|FullyQualifiedName{T}LocalZoneInForce"\n          --logger "trx;LogFileName=other-zone.trx" --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/other-zone.trx a --require-postgres b~complete partition
    the Integration zone step without the variable~ins@parts~check TestResults/integration-Rest.trx a --require-postgres b~      - name: Zone\n        env:\n          TZ: Pacific/Auckland\n        run: >-\n          dotnet test tests/Integration/I.csproj --no-build --filter "FullyQualifiedName{T}DataLiteral|FullyQualifiedName{T}LocalZoneInForce"\n          --logger "trx;LogFileName=integration-zone.trx" --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-zone.trx a --require-postgres b~does not set ORMLITE_TEST_POSTGRES
    the Integration zone step without its gate~ins@parts~check TestResults/integration-Rest.trx a --require-postgres b~      - name: Zone\n        env:\n          TZ: Pacific/Auckland\n          ORMLITE_TEST_POSTGRES: Host=tier\n        run: >-\n          dotnet test tests/Integration/I.csproj --no-build --filter "FullyQualifiedName{T}DataLiteral|FullyQualifiedName{T}LocalZoneInForce"\n          --logger "trx;LogFileName=integration-zone.trx" --results-directory TestResults --blame-crash --blame-hang-timeout 5m~has no gate step checking its own TRX
    the Integration zone step piped after its filter~ins@parts~check TestResults/integration-Rest.trx a --require-postgres b~      - name: Zone\n        env:\n          TZ: Pacific/Auckland\n          ORMLITE_TEST_POSTGRES: Host=tier\n        run: >-\n          dotnet test tests/Integration/I.csproj --no-build --filter "FullyQualifiedName{T}DataLiteral|FullyQualifiedName{T}LocalZoneInForce" | tee z.log\n          --logger "trx;LogFileName=integration-zone.trx" --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-zone.trx a --require-postgres b~hides its exit code with `|`
    the Integration zone step ending in or true~ins@parts~check TestResults/integration-Rest.trx a --require-postgres b~      - name: Zone\n        env:\n          TZ: Pacific/Auckland\n          ORMLITE_TEST_POSTGRES: Host=tier\n        run: >-\n          dotnet test tests/Integration/I.csproj --no-build --filter "FullyQualifiedName{T}DataLiteral|FullyQualifiedName{T}LocalZoneInForce" || true\n          --logger "trx;LogFileName=integration-zone.trx" --results-directory TestResults --blame-crash --blame-hang-timeout 5m\n      - run: dotnet run scripts/SkipGate.cs -- check TestResults/integration-zone.trx a --require-postgres b~hides its exit code with `|`
    literals of one filter in another order are still the partition~sub@parts~FullyQualifiedName!{T}.ConsumerBuild.&FullyQualifiedName{T}Postgres~FullyQualifiedName{T}Postgres&FullyQualifiedName!{T}.ConsumerBuild.~
    ext variable removed from the Postgres part~drop@parts~ORMLITE_TEST_POSTGRES_EXT~\
        ~ORMLITE_TEST_POSTGRES_EXT is not set
    ext variable on the consumer part~sub@parts~IntegrationConsumer\n        env:\n\
        ~IntegrationConsumer\n        env:\n          ORMLITE_TEST_POSTGRES_EXT: Host=a\n\
        ~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable on the rest part~sub@parts~IntegrationRest\n        env:\n\
        ~IntegrationRest\n        env:\n          ORMLITE_TEST_POSTGRES_EXT: Host=a\n\
        ~ORMLITE_TEST_POSTGRES_EXT must be set only
    ext variable on a part that is no longer the Postgres part~sub@parts\
        ~FullyQualifiedName!{T}.ConsumerBuild.&FullyQualifiedName{T}Postgres~FullyQualifiedName{T}Postgres\
        ~ORMLITE_TEST_POSTGRES_EXT must be set only
    18 variable removed from the Postgres part~drop@parts~ORMLITE_TEST_POSTGRES_18~\
        ~ORMLITE_TEST_POSTGRES_18 is not set
    18 variable on the consumer part~sub@parts~IntegrationConsumer\n        env:\n\
        ~IntegrationConsumer\n        env:\n          ORMLITE_TEST_POSTGRES_18: Host=a\n\
        ~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable on the rest part~sub@parts~IntegrationRest\n        env:\n\
        ~IntegrationRest\n        env:\n          ORMLITE_TEST_POSTGRES_18: Host=a\n\
        ~ORMLITE_TEST_POSTGRES_18 must be set only
    18 variable on a part that is no longer the Postgres part~sub@parts\
        ~FullyQualifiedName!{T}.ConsumerBuild.&FullyQualifiedName{T}Postgres~FullyQualifiedName{T}Postgres\
        ~ORMLITE_TEST_POSTGRES_18 must be set only
    """);

List<Case> PostureCases() => Cases("""
    no timeout~drop~timeout-minutes~~no numeric timeout-minutes
    a self-hosted runner~sub~runs-on: ubuntu-latest~runs-on: self-hosted~self-hosted runner
    no needs on the test job~drop~    needs: static~~job test must have `needs: static`
    if false on the test job~ins~    timeout-minutes: 30~    if: false~job test has `if: false`
    the wrong needs on the test job~sub~    needs: static~    needs: demo-postgres~job test must have `needs: static`
    a list of needs on the test job~sub~    needs: static~    needs: [static]~job test must have `needs: static`
    a write permission~sub~contents: read~contents: write~is not read
    a write permission on the job~ins~    timeout-minutes: 30~    permissions:\n      id-token: write~is not read
    no permissions~cut~permissions:~env:~no top-level `permissions:`
    a secret~sub~DOTNET_NOLOGO: "1"~DOTNET_NOLOGO: ${{ secrets.X }}~references a secret
    pull_request_target~sub~  pull_request:~  pull_request_target:~`pull_request_target` is not allowed
    workflow_run~ins~  push:~  workflow_run:~`workflow_run` is not allowed
    no triggers~cut~on:~permissions:~no `on:` trigger block
    a third-party action~sub~actions/checkout@v7~other/checkout@v4~is not a first-party action
    an action on a branch~sub~actions/checkout@v7~actions/checkout@main~is not a first-party action
    """);

List<Case> ReaderCases() => Cases("""
    a TAB in the indentation~sub~    timeout-minutes: 30~\ttimeout-minutes: 30~a TAB in the indentation
    a duplicated key~ins~    timeout-minutes: 30~    timeout-minutes: 31~appears twice
    a line that is no key~ins~    timeout-minutes: 30~    not a key value~cannot be read
    keywords in a comment are ignored~ins~    timeout-minutes: 30~    # uses: evil/x@v1 secrets.X continue-on-error:~
    continue-on-error in a block scalar is no key~ins~--blame-hang-timeout 10m~              continue-on-error: true~
    a filter in a block scalar is part of the command~ins~--blame-hang-timeout 10m~              --filter X~--filter
    """);
