#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
// Coverage gate for one tier (ORML-319, ORML-161 AD6). It reads ONE cobertura file of a tier (the format dotnet-coverage
// writes) and decides it. The measured assemblies are a constant of this script, exactly the five product assemblies;
// there is no exclusion of any kind (no assembly, class, attribute or waiver list): code that no test reaches is
// deleted, not excluded.
//   dotnet run scripts/CoverageGate.cs -- self-test
//   dotnet run scripts/CoverageGate.cs -- check <cobertura> --tier unit|integration --mode hard|ratchet|report
//                                          [--baseline <file>] [--stale fail|report]
//   dotnet run scripts/CoverageGate.cs -- baseline <cobertura>
// Exit codes: 0 pass, 1 gate failure (including a report that cannot be read), 2 usage.
// Modes. hard: fails below 100 percent on lines, branches and methods (and classes for --tier integration) over the
//   five assemblies; it refuses --baseline. ratchet: compares the uncovered counts with the baseline file (keyed
//   assembly, class, method) and fails when an uncovered line or branch count rises, when a method that is not in the
//   baseline is uncovered, and (--stale fail, the default) when a baseline row is stale: its method is now fully covered
//   or gone, or an uncovered count of it shrank; stale rows must be deleted or lowered so that the file only shrinks and
//   keeps no room for a later rise. --stale report prints those rows and leaves the exit code to the other checks (local
//   reading only: a CI step pins the default). report: prints a table per assembly and never fails on the numbers below
//   100 percent.
// The report must hold the five assemblies Neemle.OrmLite.Runtime, Sql, Sqlite, Postgres and Generator and no other
// (so that a settings typo cannot shrink the denominator, and a sixth assembly is a decision, not a drift), and each of
// them must have at least one branch (a report without branch data is not a measurement); every mode refuses both.
// Metric definitions (stated once, here). A method is identified by its name and signature. Its lines are the line
// elements of the method in the report; a method with no line element is not counted. A method is covered when at least
// one of its lines has hits. A class is covered when at least one line of its methods has hits, and a class without
// any line is not counted. Branches come from the condition-coverage attribute of each line, "50% (1/2)" being 2
// branches of which 1 is covered. Lines and branches are summed over the methods. The baseline is one row per method
// with an uncovered line or branch: assembly, class, method, uncovered lines, uncovered branches, tab separated,
// sorted by ordinal comparison, LF line ends, so that equal input gives equal bytes.
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

var Assemblies = new[]
{
    "Neemle.OrmLite.Runtime", "Neemle.OrmLite.Sql", "Neemle.OrmLite.Sqlite", "Neemle.OrmLite.Postgres",
    "Neemle.OrmLite.Generator",
};

const string Rt = "Neemle.OrmLite.Runtime";

if (args.Length == 1 && args[0] == "self-test") return SelfTest();
return Run(args, File.ReadAllText, Console.Out, Console.Error);

// ---- the model ----

Report Parse(string text)
{
    if (string.IsNullOrWhiteSpace(text)) throw new GateException("the report is empty");
    XDocument doc;
    try { doc = XDocument.Parse(text); }
    catch (System.Xml.XmlException e) { throw new GateException("the report is malformed: " + e.Message); }
    if (doc.Root?.Name.LocalName != "coverage") throw new GateException("the report is malformed: the root element is not `coverage`");
    var packages = doc.Root.Descendants("package").ToList();
    if (packages.Count == 0) throw new GateException("the report is empty: it has no package element");
    var report = new Report();
    var merged = new Dictionary<string, Method>();
    foreach (var package in packages)
    {
        var name = (string?)package.Attribute("name") ?? throw new GateException("the report is malformed: a package has no name");
        if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (!report.Assemblies.Contains(name)) report.Assemblies.Add(name);
        foreach (var cls in package.Descendants("class"))
        {
            var className = Clean((string?)cls.Attribute("name") ?? throw new GateException("the report is malformed: a class has no name"));
            foreach (var method in cls.Descendants("method"))
            {
                var methodName = Clean(((string?)method.Attribute("name") ?? throw new GateException("the report is malformed: a method has no name"))
                    + ((string?)method.Attribute("signature") ?? ""));
                var m = Count(name, className, methodName, method);
                if (m.Lines == 0) continue;
                merged[m.Key] = merged.TryGetValue(m.Key, out var old)
                    ? old with { Lines = old.Lines + m.Lines, UncoveredLines = old.UncoveredLines + m.UncoveredLines,
                        Branches = old.Branches + m.Branches, UncoveredBranches = old.UncoveredBranches + m.UncoveredBranches }
                    : m;
            }
        }
    }
    report.Methods = merged.Values.ToList();
    // A package without one measured line is not a measurement at all (a profiler that did not attach, a settings typo,
    // an empty output): "nothing measured" is never 100 percent.
    foreach (var name in report.Assemblies.Where(a => !report.Methods.Any(m => m.Assembly == a)))
        throw new GateException("the package " + name + " has no measured line: nothing was measured, which is not 100 percent");
    return report;
}

string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

Method Count(string assembly, string cls, string name, XElement method)
{
    int lines = 0, uncovered = 0, branches = 0, uncoveredBranches = 0;
    foreach (var line in method.Descendants("line"))
    {
        if (!int.TryParse((string?)line.Attribute("hits"), out var hits) || hits < 0)
            throw new GateException("the report is malformed: a line of " + cls + "." + name + " has no valid hits");
        lines++;
        if (hits == 0) uncovered++;
        if (!string.Equals((string?)line.Attribute("branch"), "true", StringComparison.OrdinalIgnoreCase)) continue;
        var match = Regex.Match((string?)line.Attribute("condition-coverage") ?? "", @"\((\d+)/(\d+)\)");
        if (!match.Success)
            throw new GateException("the report is malformed: a branch line of " + cls + "." + name + " has no condition-coverage");
        if (!int.TryParse(match.Groups[1].Value, out var covered) || !int.TryParse(match.Groups[2].Value, out var total))
            throw new GateException("the report is malformed: a condition-coverage of " + cls + "." + name + " is not a number of branches");
        if (covered > total) throw new GateException("the report is malformed: a condition-coverage of " + cls + "." + name + " is above its total");
        branches += total;
        uncoveredBranches += total - covered;
    }
    return new Method(assembly, cls, name, lines, uncovered, branches, uncoveredBranches);
}

// the per-assembly figures: lines, branches, methods, classes (each as covered and total)
(int L, int LT, int B, int BT, int M, int MT, int C, int CT) Figures(Report r, string assembly)
{
    var ms = r.Methods.Where(m => m.Assembly == assembly).ToList();
    var classes = ms.GroupBy(m => m.Class).ToList();
    return (ms.Sum(m => m.Lines - m.UncoveredLines), ms.Sum(m => m.Lines),
        ms.Sum(m => m.Branches - m.UncoveredBranches), ms.Sum(m => m.Branches),
        ms.Count(m => m.Covered), ms.Count, classes.Count(g => g.Any(m => m.Covered)), classes.Count);
}

// ---- the three commands ----

// the assembly set: every one of the five present, no other, each with branch data
List<string> Refusals(Report r)
{
    var f = new List<string>();
    foreach (var a in Assemblies.Where(a => !r.Assemblies.Contains(a))) f.Add("the report lacks the assembly " + a);
    foreach (var a in r.Assemblies.Where(a => !Assemblies.Contains(a)))
        f.Add("the report has an unexpected assembly " + a + " (the measured assemblies are the five of this script)");
    foreach (var a in r.Assemblies.Where(a => r.Methods.Where(m => m.Assembly == a).Sum(m => m.Branches) == 0))
        f.Add("the assembly " + a + " has zero branches: the report carries no branch data");
    return f;
}

List<string> HardFailures(Report r, string tier)
{
    var f = Refusals(r);
    foreach (var a in Assemblies.Where(a => r.Assemblies.Contains(a)))
    {
        var x = Figures(r, a);
        if (x.L < x.LT) f.Add($"{a}: lines {x.L}/{x.LT} are below 100 percent");
        if (x.B < x.BT) f.Add($"{a}: branches {x.B}/{x.BT} are below 100 percent");
        if (x.M < x.MT) f.Add($"{a}: methods {x.M}/{x.MT} are below 100 percent");
        if (tier == "integration" && x.C < x.CT) f.Add($"{a}: classes {x.C}/{x.CT} are below 100 percent");
    }
    return f;
}

string Pct(int covered, int total) => total == 0 ? "-" : (covered * 100.0 / total).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "%";

void Table(Report r, string tier, TextWriter o)
{
    o.WriteLine("assembly\tlines\tbranches\tmethods" + (tier == "integration" ? "\tclasses" : ""));
    foreach (var a in Assemblies.Concat(r.Assemblies.Where(a => !Assemblies.Contains(a))))
    {
        if (!r.Assemblies.Contains(a)) { o.WriteLine(a + "\tmissing"); continue; }
        var x = Figures(r, a);
        o.WriteLine($"{a}\t{x.L}/{x.LT} {Pct(x.L, x.LT)}\t{x.B}/{x.BT} {Pct(x.B, x.BT)}\t{x.M}/{x.MT} {Pct(x.M, x.MT)}"
            + (tier == "integration" ? $"\t{x.C}/{x.CT} {Pct(x.C, x.CT)}" : ""));
    }
}

// the baseline rows of a report, sorted by ordinal comparison
List<string> BaselineRows(Report r) => r.Methods.Where(m => m.UncoveredLines > 0 || m.UncoveredBranches > 0)
    .OrderBy(m => m.Assembly, StringComparer.Ordinal).ThenBy(m => m.Class, StringComparer.Ordinal)
    .ThenBy(m => m.Name, StringComparer.Ordinal)
    .Select(m => m.Key + "\t" + m.UncoveredLines + "\t" + m.UncoveredBranches).ToList();

Dictionary<string, (int Lines, int Branches)> ReadBaseline(string text)
{
    var rows = new Dictionary<string, (int, int)>();
    foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0))
    {
        var p = line.Split('\t');
        if (p.Length != 5 || !int.TryParse(p[3], out var l) || !int.TryParse(p[4], out var b) || l < 0 || b < 0 || l + b == 0)
            throw new GateException("the baseline has a malformed row: " + line);
        var key = p[0] + "\t" + p[1] + "\t" + p[2];
        if (!rows.TryAdd(key, (l, b))) throw new GateException("the baseline has a duplicate row: " + key);
    }
    return rows;
}

// returns the failures and the stale rows separately, so that --stale report can print the second without failing on it
(List<string> Failures, List<string> Stale) Ratchet(Report r, string baselineText)
{
    var f = Refusals(r);
    var stale = new List<string>();
    var baseline = ReadBaseline(baselineText);
    foreach (var m in r.Methods.Where(m => m.UncoveredLines > 0 || m.UncoveredBranches > 0))
    {
        if (!baseline.TryGetValue(m.Key, out var old))
            f.Add("a new uncovered method: " + m.Key.Replace('\t', ' ') + " (" + m.UncoveredLines + " lines, " + m.UncoveredBranches + " branches)");
        else if (m.UncoveredLines > old.Lines)
            f.Add("uncovered lines rose from " + old.Lines + " to " + m.UncoveredLines + ": " + m.Key.Replace('\t', ' '));
        else if (m.UncoveredBranches > old.Branches)
            f.Add("uncovered branches rose from " + old.Branches + " to " + m.UncoveredBranches + ": " + m.Key.Replace('\t', ' '));
        else if (m.UncoveredLines < old.Lines || m.UncoveredBranches < old.Branches)
            stale.Add("stale baseline row (its uncovered count shrank, lower it to " + m.UncoveredLines + " lines, " + m.UncoveredBranches + " branches): "
                + m.Key.Replace('\t', ' '));
    }
    var open = r.Methods.Where(m => m.UncoveredLines > 0 || m.UncoveredBranches > 0).Select(m => m.Key).ToHashSet();
    foreach (var key in baseline.Keys.Where(k => !open.Contains(k)).OrderBy(k => k, StringComparer.Ordinal))
        stale.Add("stale baseline row (fully covered or its method is gone, delete it): " + key.Replace('\t', ' '));
    return (f, stale);
}

int Usage(TextWriter e, string why)
{
    e.WriteLine(why);
    e.WriteLine("usage: CoverageGate.cs self-test | baseline <cobertura> | check <cobertura> --tier unit|integration "
        + "--mode hard|ratchet|report [--baseline <file>] [--stale fail|report]");
    return 2;
}

int Run(string[] a, Func<string, string> read, TextWriter o, TextWriter e)
{
    try
    {
        if (a.Length == 2 && a[0] == "baseline")
        {
            var measured = Parse(read(a[1]));
            var refused = Refusals(measured);
            foreach (var m in refused) e.WriteLine("FAIL: " + m);
            if (refused.Count > 0) return 1;
            foreach (var row in BaselineRows(measured)) o.Write(row + "\n");
            return 0;
        }
        if (a.Length < 2 || a[0] != "check") return Usage(e, "unknown command");
        string? tier = null, mode = null, baseline = null, stale = null;
        for (var i = 2; i < a.Length; i += 2)
        {
            if (i + 1 >= a.Length) return Usage(e, "the option " + a[i] + " has no value");
            switch (a[i])
            {
                case "--tier": tier = a[i + 1]; break;
                case "--mode": mode = a[i + 1]; break;
                case "--baseline": baseline = a[i + 1]; break;
                case "--stale": stale = a[i + 1]; break;
                default: return Usage(e, "unknown option " + a[i]);
            }
        }
        if (tier is not ("unit" or "integration")) return Usage(e, "--tier must be unit or integration");
        if (mode is not ("hard" or "ratchet" or "report")) return Usage(e, "--mode must be hard, ratchet or report");
        if (stale is not (null or "fail" or "report")) return Usage(e, "--stale must be fail or report");
        if (mode != "ratchet" && baseline is not null) return Usage(e, "--baseline is refused outside --mode ratchet (a hard gate has no baseline)");
        if (mode != "ratchet" && stale is not null) return Usage(e, "--stale belongs to --mode ratchet only");
        if (mode == "ratchet" && baseline is null) return Usage(e, "--mode ratchet needs --baseline <file>");
        var report = Parse(read(a[1]));
        List<string> failures;
        if (mode == "report")
        {
            Table(report, tier, o);
            failures = Refusals(report);
        }
        else if (mode == "hard") failures = HardFailures(report, tier);
        else
        {
            var (f, rows) = Ratchet(report, read(baseline!));
            failures = f;
            foreach (var row in rows)
                if ((stale ?? "fail") == "fail") failures.Add(row); else o.WriteLine("report: " + row);
        }
        foreach (var f in failures) e.WriteLine("FAIL: " + f);
        if (failures.Count == 0) o.WriteLine("PASS: the " + tier + " tier meets the " + mode + " gate.");
        return failures.Count == 0 ? 0 : 1;
    }
    catch (GateException g)
    {
        e.WriteLine("FAIL: " + g.Message);
        return 1;
    }
    catch (IOException io)
    {
        e.WriteLine("FAIL: " + io.Message);
        return 1;
    }
}

// ---- self-test: dotnet-coverage-shaped fixtures; every refusal has a case that fails when its check is removed ----

string L(int n, int hits) => $"<line number=\"{n}\" hits=\"{hits}\" branch=\"False\" />";
string Br(int n, int hits, int cov, int tot) =>
    $"<line number=\"{n}\" hits=\"{hits}\" branch=\"True\" condition-coverage=\"{cov * 100 / tot}% ({cov}/{tot})\">"
    + "<conditions><condition number=\"0\" type=\"jump\" coverage=\"" + (cov * 100 / tot) + "%\" /></conditions></line>";
string Meth(string name, params string[] lines) =>
    $"<method name=\"{name}\" signature=\"()\" line-rate=\"1\" branch-rate=\"1\" complexity=\"1\"><lines>{string.Concat(lines)}</lines></method>";
string Cls(string name, params string[] methods) =>
    $"<class name=\"{name}\" filename=\"{name}.cs\" line-rate=\"1\" branch-rate=\"1\" complexity=\"1\"><methods>{string.Concat(methods)}</methods></class>";
string Pkg(string name, params string[] classes) =>
    $"<package name=\"{name}\" line-rate=\"1\" branch-rate=\"1\" complexity=\"1\"><classes>{string.Concat(classes)}</classes></package>";
string Doc(params string[] packages) =>
    "<?xml version=\"1.0\" encoding=\"utf-8\"?><coverage line-rate=\"1\" branch-rate=\"1\" version=\"1.9\" timestamp=\"1\" "
    + "lines-covered=\"1\" lines-valid=\"1\" branches-covered=\"1\" branches-valid=\"1\"><sources /><packages>"
    + string.Concat(packages) + "</packages></coverage>";
string Full() => "Neemle.OrmLite.Runtime Neemle.OrmLite.Sql Neemle.OrmLite.Sqlite Neemle.OrmLite.Postgres Neemle.OrmLite.Generator";
// the five assemblies, each with a class A with one fully covered method M (two lines and a covered 2-of-2 branch);
// `only` replaces the classes of one assembly, `without` leaves one out, `extra` adds a package
string Five(string? only = null, string? classes = null, string? without = null, string? extra = null)
{
    var packages = Full().Split(' ').Where(a => a != without).Select(a => Pkg(a + ".dll",
        a == only ? classes! : Cls("A", Meth("M", L(1, 3), Br(2, 3, 2, 2))))).ToList();
    if (extra is not null) packages.Add(Pkg(extra, Cls("A", Meth("M", Br(1, 1, 2, 2)))));
    return Doc(packages.ToArray());
}

int SelfTest()
{
    var failed = 0;
    var files = new Dictionary<string, string>();
    int Go(string cli, out string output, out string error)
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        var code = Run(cli.Split(' ', StringSplitOptions.RemoveEmptyEntries), n => files.TryGetValue(n, out var t) ? t : throw new IOException("no file " + n), o, e);
        output = o.ToString();
        error = e.ToString();
        return code;
    }
    void Case(string name, string cli, int exit, string? text = null, bool inOutput = false, bool absent = false)
    {
        var code = Go(cli, out var o, out var e);
        var all = inOutput ? o : e;
        var ok = code == exit && (text is null || (all.Contains(text, StringComparison.Ordinal) != absent));
        if (!ok)
        {
            failed++;
            Console.Error.WriteLine($"SELF-TEST FAIL: {name}: exit {code} (want {exit}), `{text}` {(absent ? "must be absent" : "wanted")} in: {all.Trim()}");
        }
    }

    files["good"] = Five();
    Case("a fully covered report passes hard (unit)", "check good --tier unit --mode hard", 0);
    Case("a fully covered report passes hard (integration)", "check good --tier integration --mode hard", 0);

    files["line"] = Five(Rt, Cls("A", Meth("M", Br(1, 3, 2, 2), L(2, 0))));
    Case("a line below 100 fails hard", "check line --tier unit --mode hard", 1, Rt + ": lines 1/2");
    files["branch"] = Five(Rt, Cls("A", Meth("M", L(1, 3), Br(2, 3, 1, 2))));
    Case("a branch below 100 fails hard", "check branch --tier unit --mode hard", 1, Rt + ": branches 1/2");
    Case("a covered line does not fail the branch metric", "check line --tier unit --mode hard", 1, "branches", absent: true);
    files["method"] = Five(Rt, Cls("A", Meth("M", Br(1, 3, 2, 2)), Meth("N", L(5, 0))));
    Case("a method below 100 fails hard", "check method --tier unit --mode hard", 1, Rt + ": methods 1/2");
    files["class"] = Five(Rt, Cls("A", Meth("M", Br(1, 3, 2, 2))) + Cls("B", Meth("N", L(5, 0))));
    Case("a class below 100 fails hard on the integration tier", "check class --tier integration --mode hard", 1, Rt + ": classes 1/2");
    Case("the unit tier has no class metric", "check class --tier unit --mode hard", 1, "classes", absent: true);

    files["fourAssemblies"] = Five(without: "Neemle.OrmLite.Generator");
    Case("a report lacking an assembly fails", "check fourAssemblies --tier unit --mode hard", 1, "lacks the assembly Neemle.OrmLite.Generator");
    files["core"] = Five(without: "Neemle.OrmLite.Postgres", extra: "Neemle.OrmLite.Core");
    Case("a report lacking one and holding a stale name fails both ways", "check core --tier unit --mode hard", 1, "unexpected assembly Neemle.OrmLite.Core");
    files["sixth"] = Five(extra: "Neemle.OrmLite.Extra");
    Case("a sixth assembly fails", "check sixth --tier unit --mode hard", 1, "unexpected assembly Neemle.OrmLite.Extra");
    files["empty"] = "";
    Case("an empty file fails", "check empty --tier unit --mode hard", 1, "the report is empty");
    files["broken"] = "<coverage><packages>";
    Case("a malformed file fails", "check broken --tier unit --mode hard", 1, "the report is malformed");
    files["noPackages"] = Doc();
    Case("a report without packages fails", "check noPackages --tier unit --mode hard", 1, "no package element");
    files["notCoverage"] = "<report />";
    Case("a file that is not a coverage report fails", "check notCoverage --tier unit --mode hard", 1, "root element is not `coverage`");
    files["noHits"] = Five(Rt, Cls("A", Meth("M", "<line number=\"1\" branch=\"False\" />")));
    Case("a line without hits fails", "check noHits --tier unit --mode hard", 1, "no valid hits");
    files["noCondition"] = Five(Rt, Cls("A", Meth("M", "<line number=\"1\" hits=\"1\" branch=\"True\" />")));
    Case("a branch line without condition-coverage fails", "check noCondition --tier unit --mode hard", 1, "no condition-coverage");
    // nothing measured is not 100 percent (a profiler that did not attach, a settings typo, an empty output)
    files["emptyFive"] = Doc(Full().Split(' ').Select(a => Pkg(a + ".dll")).ToArray());
    Case("five packages with no class at all fail hard (unit)", "check emptyFive --tier unit --mode hard", 1, "has no measured line");
    Case("five packages with no class at all fail hard (integration)", "check emptyFive --tier integration --mode hard", 1, "has no measured line");
    Case("five packages with no class at all fail in report mode too", "check emptyFive --tier unit --mode report", 1, "has no measured line");
    files["noLineMethod"] = Five(Rt, Cls("A", Meth("M")));
    Case("a required package whose only method has no line fails", "check noLineMethod --tier unit --mode hard", 1, "has no measured line");
    files["oneEmpty"] = Five(Rt, "");
    Case("one required package without any class fails", "check oneEmpty --tier unit --mode hard", 1, "Neemle.OrmLite.Runtime has no measured line");
    files["bigNumber"] = Five(Rt, Cls("A", Meth("M", "<line number=\"1\" hits=\"1\" branch=\"True\" condition-coverage=\"50% (99999999999/99999999999)\" />")));
    Case("an over-long branch count is a failure line, not a stack", "check bigNumber --tier unit --mode hard", 1, "not a number of branches");
    Case("a missing file fails", "check nothing --tier unit --mode hard", 1, "no file nothing");

    // the metric definitions on a dotnet-coverage-shaped fixture
    files["twoLines"] = Five(Rt, Cls("A", Meth("M", Br(1, 5, 2, 2), L(2, 0))));
    Case("a method with one line hit is covered", "check twoLines --tier integration --mode hard", 1, "methods", absent: true);
    Case("a class with a covered and an uncovered method is covered", "check method --tier integration --mode hard", 1, "classes", absent: true);
    Case("a class with one line hit is covered", "check twoLines --tier integration --mode hard", 1, "classes", absent: true);
    Case("... while its missed line still fails the lines", "check twoLines --tier integration --mode hard", 1, Rt + ": lines 1/2");
    files["branches"] = Five(Rt, Cls("A", Meth("M", Br(1, 1, 2, 2), Br(2, 1, 1, 4), L(3, 1))));
    Case("branches are the sum of the condition-coverage fractions", "check branches --tier unit --mode hard", 1, Rt + ": branches 3/6");
    files["pkgNoDll"] = Five().Replace("Neemle.OrmLite.Sql.dll", "Neemle.OrmLite.Sql");
    Case("a package named without .dll is the same assembly", "check pkgNoDll --tier unit --mode hard", 0);

    // usage
    Case("hard refuses a baseline argument", "check good --tier unit --mode hard --baseline b", 2, "refused");
    Case("report refuses a baseline argument", "check good --tier unit --mode report --baseline b", 2, "refused");
    Case("ratchet needs a baseline", "check good --tier unit --mode ratchet", 2, "needs --baseline");
    Case("an exclusion option does not exist", "check good --tier unit --mode hard --exclude Foo", 2, "unknown option --exclude");
    Case("the tier is required", "check good --mode hard", 2, "--tier must be");
    Case("the mode is required", "check good --tier unit", 2, "--mode must be");
    Case("a bad stale value is refused", "check good --tier unit --mode ratchet --baseline b --stale maybe", 2, "--stale must be");
    Case("stale belongs to ratchet", "check good --tier unit --mode hard --stale report", 2, "ratchet only");

    // report mode
    Case("report never fails on a number below 100", "check line --tier unit --mode report", 0, "1/2 50.00%", inOutput: true);
    Case("report prints the class column for integration", "check good --tier integration --mode report", 0, "classes", inOutput: true);
    Case("report refuses a missing assembly", "check fourAssemblies --tier unit --mode report", 1, "lacks the assembly Neemle.OrmLite.Generator");
    Case("report refuses a sixth assembly", "check sixth --tier integration --mode report", 1, "unexpected assembly Neemle.OrmLite.Extra");
    files["noBranch"] = Five(Rt, Cls("A", Meth("M", L(1, 3), L(2, 3))));
    const string Branchless = Rt + " has zero branches";
    Case("an assembly with zero branches fails hard", "check noBranch --tier unit --mode hard", 1, Branchless);
    Case("an assembly with zero branches fails report mode (unit)", "check noBranch --tier unit --mode report", 1, Branchless);
    Case("an assembly with zero branches fails report mode (integration)", "check noBranch --tier integration --mode report", 1, Branchless);
    Case("a refused report still prints its table", "check noBranch --tier unit --mode report", 1, "2/2 100.00%", inOutput: true);
    Case("a refused report prints no pass line", "check noBranch --tier unit --mode report", 1, "PASS", inOutput: true, absent: true);
    Case("a report with branch data passes report mode", "check good --tier unit --mode report", 0, "PASS", inOutput: true);
    Case("report fails on an unreadable file", "check broken --tier unit --mode report", 1, "malformed");

    // baseline: deterministic and sorted
    var mixedA = Five(Rt, Cls("B", Meth("Z", L(1, 0)), Meth("Y", L(2, 0), L(3, 1))) + Cls("A", Meth("M", Br(1, 1, 1, 2))));
    files["mixedA"] = mixedA;
    files["mixedB"] = mixedA.Replace("<class name=\"B\"", "<class name=\"B\" extra=\"1\"");
    Go("baseline mixedA", out var b1, out _);
    Go("baseline mixedA", out var b1b, out _);
    Go("baseline mixedB", out var b2, out _);
    var want = Rt + "\tA\tM()\t0\t1\n" + Rt + "\tB\tY()\t1\t0\n" + Rt + "\tB\tZ()\t1\t0\n";
    if (b1 != want || b1b != b1 || b2 != b1)
    {
        failed++;
        Console.Error.WriteLine("SELF-TEST FAIL: the baseline is not sorted and deterministic: " + b1.Replace("\n", "|"));
    }
    var reordered = Five(Rt, Cls("A", Meth("M", Br(1, 1, 1, 2))) + Cls("B", Meth("Y", L(2, 0), L(3, 1)), Meth("Z", L(1, 0))));
    files["reordered"] = reordered;
    Go("baseline reordered", out var b3, out _);
    if (b3 != b1) { failed++; Console.Error.WriteLine("SELF-TEST FAIL: the baseline depends on the order of the report"); }
    Go("baseline good", out var bGood, out _);
    if (bGood != "") { failed++; Console.Error.WriteLine("SELF-TEST FAIL: a fully covered report has baseline rows"); }

    files["sixthBaseline"] = Five(extra: "Neemle.OrmLite.Extra");
    Case("baseline refuses a report with a sixth assembly", "baseline sixth", 1, "unexpected assembly Neemle.OrmLite.Extra");
    Case("baseline refuses a report lacking an assembly", "baseline fourAssemblies", 1, "lacks the assembly");
    Case("baseline refuses a report with nothing measured", "baseline emptyFive", 1, "has no measured line");

    // ratchet
    files["base"] = b1;
    Case("ratchet passes on the same report", "check mixedA --tier unit --mode ratchet --baseline base", 0);
    files["fewer"] = Five(Rt, Cls("B", Meth("Z", L(1, 0)), Meth("Y", L(2, 1), L(3, 1))) + Cls("A", Meth("M", Br(1, 1, 1, 2))));
    Case("ratchet reports Y fully covered as stale and fails by default", "check fewer --tier unit --mode ratchet --baseline base", 1, "stale baseline row");
    Case("--stale fail is the default spelled out", "check fewer --tier unit --mode ratchet --baseline base --stale fail", 1, "stale baseline row");
    Case("--stale report prints the stale row and passes", "check fewer --tier unit --mode ratchet --baseline base --stale report", 0, "report: stale baseline row", inOutput: true);
    files["staleAndRise"] = Five(Rt, Cls("B", Meth("Z", L(1, 0), L(4, 0)), Meth("Y", L(2, 1), L(3, 1))) + Cls("A", Meth("M", Br(1, 1, 1, 2))));
    Case("--stale report leaves the other checks failing", "check staleAndRise --tier unit --mode ratchet --baseline base --stale report", 1, "uncovered lines rose from 1 to 2");
    files["gone"] = Five(Rt, Cls("B", Meth("Z", L(1, 0))) + Cls("A", Meth("M", Br(1, 1, 1, 2))));
    Case("a baseline row whose method is gone is stale", "check gone --tier unit --mode ratchet --baseline base", 1, "stale baseline row");
    files["linesRise"] = Five(Rt, Cls("B", Meth("Z", L(1, 0), L(4, 0)), Meth("Y", L(2, 0), L(3, 1))) + Cls("A", Meth("M", Br(1, 1, 1, 2))));
    Case("a rising uncovered line count fails", "check linesRise --tier unit --mode ratchet --baseline base", 1, "uncovered lines rose from 1 to 2");
    files["branchesRise"] = Five(Rt, Cls("B", Meth("Z", L(1, 0)), Meth("Y", L(2, 0), L(3, 1))) + Cls("A", Meth("M", Br(1, 1, 0, 2))));
    Case("a rising uncovered branch count fails", "check branchesRise --tier unit --mode ratchet --baseline base", 1, "uncovered branches rose from 1 to 2");
    files["newMethod"] = Five(Rt, Cls("B", Meth("Z", L(1, 0)), Meth("Y", L(2, 0), L(3, 1)), Meth("X", L(7, 0))) + Cls("A", Meth("M", Br(1, 1, 1, 2))));
    Case("a new uncovered method fails", "check newMethod --tier unit --mode ratchet --baseline base", 1, "a new uncovered method: " + Rt + " B X()");
    files["newClass"] = Five(Rt, Cls("B", Meth("Z", L(1, 0)), Meth("Y", L(2, 0), L(3, 1))) + Cls("A", Meth("M", Br(1, 1, 1, 2))) + Cls("C", Meth("Q", L(9, 0))));
    Case("a new uncovered class fails", "check newClass --tier unit --mode ratchet --baseline base", 1, "a new uncovered method: " + Rt + " C Q()");
    files["fewerRows"] = Five(Rt, Cls("B", Meth("Z", L(1, 0)), Meth("Y", L(2, 0), L(3, 1))) + Cls("A", Meth("M", Br(1, 1, 2, 2))));
    Case("the branch row of A.M fully covered is stale", "check fewerRows --tier unit --mode ratchet --baseline base", 1, Rt + " A M()");
    files["shrink"] = Five(Rt, Cls("B", Meth("Z", L(1, 0), L(4, 1)), Meth("Y", L(2, 0), L(3, 1))) + Cls("A", Meth("M", Br(1, 1, 1, 2))));
    files["bigBase"] = Rt + "\tB\tZ()\t2\t0\n" + Rt + "\tB\tY()\t1\t0\n" + Rt + "\tA\tM()\t0\t1\n";
    Case("an uncovered line count that shrinks, not to zero, is stale and fails", "check shrink --tier unit --mode ratchet --baseline bigBase", 1,
        "shrank, lower it to 1 lines, 0 branches): " + Rt + " B Z()");
    files["bigBranchBase"] = Rt + "\tA\tM()\t0\t2\n" + Rt + "\tB\tY()\t1\t0\n" + Rt + "\tB\tZ()\t1\t0\n";
    Case("an uncovered branch count that shrinks, not to zero, is stale and fails", "check mixedA --tier unit --mode ratchet --baseline bigBranchBase", 1,
        "shrank, lower it to 0 lines, 1 branches): " + Rt + " A M()");
    Case("--stale report prints the shrunk row and passes", "check shrink --tier unit --mode ratchet --baseline bigBase --stale report", 0,
        "report: stale baseline row (its uncovered count shrank", inOutput: true);
    Case("ratchet keeps the assembly check", "check fourAssemblies --tier unit --mode ratchet --baseline base", 1, "lacks the assembly");
    files["emptyBase"] = "";
    Case("an assembly with zero branches fails ratchet", "check noBranch --tier unit --mode ratchet --baseline emptyBase", 1, Rt + " has zero branches");
    Case("baseline refuses an assembly with zero branches", "baseline noBranch", 1, Rt + " has zero branches");
    files["badBase"] = "Runtime\tA\n";
    Case("a malformed baseline fails", "check mixedA --tier unit --mode ratchet --baseline badBase", 1, "malformed row");
    files["dupBase"] = b1 + b1;
    Case("a duplicate baseline row fails", "check mixedA --tier unit --mode ratchet --baseline dupBase", 1, "duplicate row");
    files["zeroBase"] = Rt + "\tA\tM()\t0\t0\n";
    Case("a baseline row of zero uncovered fails as malformed", "check mixedA --tier unit --mode ratchet --baseline zeroBase", 1, "malformed row");

    Console.WriteLine("self-test: " + (failed == 0 ? "all cases hold" : failed + " failed"));
    return failed == 0 ? 0 : 1;
}

// ---- the model types ----

// one method of a report: its key and its counts
record Method(string Assembly, string Class, string Name, int Lines, int UncoveredLines, int Branches, int UncoveredBranches)
{
    public bool Covered => Lines > UncoveredLines;
    public string Key => Assembly + "\t" + Class + "\t" + Name;
}

class Report
{
    public List<string> Assemblies = [];
    public List<Method> Methods = [];
}

class GateException(string message) : Exception(message);
