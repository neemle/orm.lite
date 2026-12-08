#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
using System.Text.RegularExpressions;

// ComposeCoherence keeps the PostgreSQL image major and the host ports written once (ORML-79). The compose files are
// the source: the image default and the host port default of tests/compose.yaml, the image and the host port of
// demo/compose.yaml; the two further servers of tests/compose.yaml, both the official image, have their own image and
// port defaults: postgres-ext (ORML-440, the first server's major) and postgres-18 (ORML-441, major 18, which still
// accepts standard_conforming_strings = off). Everything else that repeats a value (ci.yml, the development and demo
// docs, the CHANGELOG, the comments of the compose files) must say the same, so a change to a source that misses a
// repetition fails here instead of in a hosted run.
//   check          the container port of every server is 5432, the major of postgres-ext is the first server's and
//                  the one of postgres-18 is 18 and not the first server's, the four host ports differ, every
//                  repetition of a major and of a port equals its source (a connection string or a port variable, and
//                  a bare number in prose after a server's name or "the demo" or "the first server" too; a line
//                  that names two servers is read server by server, the text after a name belonging to it until the
//                  other server's name), a server's `ports:` list holds exactly its own entry once, spelled with its
//                  own port variable, and the first server's command sets max_prepared_transactions to a positive
//                  number
//   self-test      a passing fixture, the rows of this file and the rows of
//                  scripts/fixtures/compose-coherence/rows.txt (one mutated negative per assertion, positive controls)
// scripts/StageShape.cs requires the two steps of the ci.yml static job (stage 1) that run this script.
internal static class ComposeCoherence
{
    private const RegexOptions Opt = RegexOptions.CultureInvariant | RegexOptions.Multiline;

    private static readonly string[] Paths =
    [
        ".github/workflows/ci.yml", "tests/compose.yaml", "demo/compose.yaml", "docs/development.md", "demo/README.md",
        "CHANGELOG.md",
    ];

    private static readonly Regex TestImage =
        new(@"^\s*image:\s*\$\{ORMLITE_TEST_PG_IMAGE:-neemle/pg\.lite:(?<major>\d+)\}", Opt);
    private static readonly Regex TestPort =
        new(@"""127\.0\.0\.1:\$\{ORMLITE_TEST_PG_PORT:-(?<host>\d+)\}:(?<container>\d+)""", Opt);
    // The server argument that turns PREPARE TRANSACTION on (the default 0 disables it): a `command:` line of the
    // postgres service in exec form, not a comment (ORML-152, the prepared-transaction proof needs it).
    private static readonly Regex PreparedSetting =
        new(@"^\s*command:\s*\[[^\]\r\n]*""max_prepared_transactions=[1-9]\d*""", Opt);
    private static readonly Regex DemoImage = new(@"^\s*image:\s*neemle/pg\.lite:(?<major>\d+)\s*$", Opt);
    private static readonly Regex DemoPort = new(@"""127\.0\.0\.1:(?<host>\d+):(?<container>\d+)""", Opt);

    // What names a server on a line: its service, its connection variable or one of its own variables. The text after
    // a name belongs to that server up to the name of the other one (the nearest name decides), on the same line.
    private const string OfExt = "(?:postgres-ext|PG_EXT|POSTGRES_EXT)";
    private const string OfThird = "(?:postgres-18|PG_18|POSTGRES_18)";
    private const string AnyVariable = "ORMLITE_(?:TEST|AOT)_POSTGRES";
    private const string Tag = @"(?<![\w/.])postgres:(\d+)-alpine";

    private static string Until(string name) => "(?:(?!" + name + @")[^\r\n])*";

    // A further test server of the official image: the alpine major-line tag and its own loopback port, with the
    // variables that carry them and the patterns that find them repeated elsewhere (the image major, a connection
    // string or the port variable, a number in prose after the name or after "host port").
    private sealed record Official(string Service, string ImageVariable, string PortVariable, string Other)
    {
        public string? FixedMajor { get; init; }
        public Regex Image { get; } =
            new(@"^\s*image:\s*\$\{" + ImageVariable + @":-postgres:(?<major>\d+)-alpine\}", Opt);
        public Regex Port { get; } =
            new(@"""127\.0\.0\.1:\$\{" + PortVariable + @":-(?<host>\d+)\}:(?<container>\d+)""", Opt);
        public Regex MajorUse { get; init; } = null!;
        public Regex PortUse => new(Variable() + "(?:(?!" + AnyVariable + @")[^\r\n])*?(?<!\w)Port=(\d+)|"
            + PortVariable + @"\W+(?:default\s+)?(\d+)", Opt);
        public Regex PortProse => new(@"\b" + Service + @"(?!-)[\s#]+(?:has\s+|uses\s+)?(\d{4,5})\b|\b" + Service
            + @"(?:(?!" + Other + @")[\s\S]){0,300}?host port\s+(\d{4,5})\b", Opt);
        private string Variable() => "ORMLITE_TEST_" + (Service == "postgres-ext" ? "POSTGRES_EXT" : "POSTGRES_18");
    }

    private static readonly Official Ext =
        new("postgres-ext", "ORMLITE_TEST_PG_EXT_IMAGE", "ORMLITE_TEST_PG_EXT_PORT", "postgres-18")
        {
            MajorUse = new("(?<!" + OfThird + Until(OfExt) + ")" + Tag, Opt),
        };

    private static readonly Official Third =
        new("postgres-18", "ORMLITE_TEST_PG_18_IMAGE", "ORMLITE_TEST_PG_18_PORT", "postgres-ext")
        {
            FixedMajor = "18",
            MajorUse = new("(?<=" + OfThird + Until(OfExt) + ")" + Tag, Opt),
        };

    // The repetitions of the first server and of the demo. A connection string is the first server's unless the
    // nearest variable name before it on its line is the second's or the third's.
    private static readonly Regex Major = new(@"neemle/pg\.lite:(\d+)", Opt);
    private static readonly Regex TestUse = new(
        "(?<!ORMLITE_TEST_POSTGRES_(?:EXT|18)" + Until(AnyVariable) + @")(?<!\w)Port=(\d+)"
        + @"|ORMLITE_TEST_PG_PORT\W+(?:default\s+)?(\d+)", Opt);
    // Prose that repeats a port as a bare number ("the demo has 55432, the first server 55433"): the number after the
    // words names the demo's or the first server's port, across a line break too.
    private static readonly Regex DemoProse = new(@"\bdemo(?:'s)?[\s#]+(?:has\s+|uses\s+)?(\d{4,5})\b", Opt);
    private static readonly Regex TestProse = new(@"\bfirst server(?:'s)?[\s#]+(?:has\s+|uses\s+)?(\d{4,5})\b", Opt);
    private static readonly Regex DemoUse = new(@"(?:OrmLite__Port[=:]\s*""?|127\.0\.0\.1:)(\d+)", Opt);

    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "self-test") return SelfTest();
        if (args.Length == 1 && args[0] == "check") return Check();
        Console.Error.WriteLine("usage: ComposeCoherence.cs check | self-test");
        return 2;
    }

    private static string Root()
    {
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
        throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
    }

    private static int Check()
    {
        var root = Root();
        var missing = Paths.Where(p => !File.Exists(Path.Combine(root, p))).ToList();
        foreach (var path in missing) Console.Error.WriteLine("FAIL: the file " + path + " does not exist");
        if (missing.Count > 0) return 1;
        var texts = Paths.ToDictionary(p => p, p => File.ReadAllText(Path.Combine(root, p)));
        var fails = Judge(texts);
        foreach (var message in fails) Console.Error.WriteLine("FAIL: " + message);
        if (fails.Count == 0) Console.WriteLine("PASS: the image major and the host ports agree everywhere.");
        return fails.Count == 0 ? 0 : 1;
    }

    // The lines of one service of a compose file: from `  <name>:` to the next line that is neither blank, a comment nor
    // indented deeper than a service key. Null when the file has no such service.
    private static string? ServiceBlock(string text, string name)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.FindIndex(lines, l => l.TrimEnd() == "  " + name + ":");
        if (start < 0) return null;
        var end = start + 1;
        while (end < lines.Length && (lines[end].Trim().Length == 0 || lines[end].TrimStart().StartsWith('#')
            || lines[end].StartsWith("    ", StringComparison.Ordinal))) end++;
        return string.Join('\n', lines[start..end]);
    }

    private static Match? Pick(IReadOnlyDictionary<string, string> t, string file, Regex pattern, string what,
        List<string> f)
    {
        var match = pattern.Match(t[file]);
        if (!match.Success) f.Add(file + " has no " + what);
        return match.Success ? match : null;
    }

    private static List<string> Judge(IReadOnlyDictionary<string, string> t)
    {
        var f = new List<string>();
        var compose = t["tests/compose.yaml"];
        var (testImage, testPort) = FirstServer(t, f);
        var demoImage = Pick(t, "demo/compose.yaml", DemoImage, "image line", f);
        var demoPort = Pick(t, "demo/compose.yaml", DemoPort, "loopback port line", f);
        var ext = ServerLines(compose, Ext, f);
        var third = ServerLines(compose, Third, f);
        if (testImage is null || testPort is null || demoImage is null || demoPort is null) return f;
        foreach (var (label, port) in new[] { ("tests/compose.yaml", testPort), ("demo/compose.yaml", demoPort) })
            if (port.Groups["container"].Value != "5432")
                f.Add(label + " maps its host port to container port " + port.Groups["container"].Value + ", not 5432");
        var major = testImage.Groups["major"].Value;
        if (demoImage.Groups["major"].Value != major)
            f.Add("the demo image major " + demoImage.Groups["major"].Value + " differs from the tests image major "
                + major);
        var taken = new List<(string Name, string Port)>
            { ("tests", testPort.Groups["host"].Value), ("demo", demoPort.Groups["host"].Value) };
        if (taken[0].Port == taken[1].Port) f.Add("the tests and the demo publish the same host port " + taken[0].Port);
        var readExt = OfficialJudge(Ext, ext, major, [.. taken], f);
        if (readExt is not null) taken.Add(("postgres-ext", readExt.Value.Port));
        var readThird = OfficialJudge(Third, third, major, [.. taken], f);
        Repetitions(t, (major, taken[0].Port, taken[1].Port), [(Ext, readExt), (Third, readThird)], f);
        return f;
    }

    // The first server: its image and port lines, the PREPARE TRANSACTION setting on its own service, its ports list.
    private static (Match? Image, Match? Port) FirstServer(IReadOnlyDictionary<string, string> t, List<string> f)
    {
        var image = Pick(t, "tests/compose.yaml", TestImage, "image line with an image default", f);
        var port = Pick(t, "tests/compose.yaml", TestPort, "loopback port line with a port default", f);
        var postgres = ServiceBlock(t["tests/compose.yaml"], "postgres");
        if (postgres is null) f.Add("tests/compose.yaml has no postgres service");
        else if (!PreparedSetting.IsMatch(postgres))
            f.Add("tests/compose.yaml has no postgres command argument max_prepared_transactions=<positive integer> "
                + "on the postgres service (the server refuses PREPARE TRANSACTION at its default 0, and the "
                + "prepared-transaction proof needs it; a command of another service does not count)");
        if (postgres is not null && port is not null) OnlyPort(postgres, "postgres", "ORMLITE_TEST_PG_PORT", port, f);
        return (image, port);
    }

    // The image and the loopback port lines of one official-image service (null where a line or the service is
    // missing).
    private static (Match? Image, Match? Port) ServerLines(string compose, Official server, List<string> f)
    {
        var block = ServiceBlock(compose, server.Service);
        if (block is null)
        {
            f.Add("tests/compose.yaml has no " + server.Service + " service");
            return (null, null);
        }
        var image = server.Image.Match(block);
        var port = server.Port.Match(block);
        if (!image.Success)
            f.Add("tests/compose.yaml has no " + server.Service + " image line with an image default "
                + "(${" + server.ImageVariable + ":-postgres:<major>-alpine})");
        if (!port.Success)
            f.Add("tests/compose.yaml has no " + server.Service + " loopback port line with a port default");
        else OnlyPort(block, server.Service, server.PortVariable, port, f);
        return (image.Success ? image : null, port.Success ? port : null);
    }

    // The ports list of a service block holds exactly one entry, the service's own: the host and the container port of
    // the line the rules above read, spelled with the service's own port variable. Every other entry, whatever its
    // spelling (double-quoted, single-quoted or bare, with or without an address, a range or a protocol, in block or
    // flow style), another variable with the same numbers and the own entry a second time included, is a failure.
    private static void OnlyPort(string block, string service, string variable, Match own, List<string> f)
    {
        var mine = (Host: own.Groups["host"].Value, Container: own.Groups["container"].Value);
        var seen = false;
        foreach (var entry in PortEntries(block))
        {
            var (host, container) = PortOf(entry);
            var foreign = Regex.Matches(entry, @"\$\{(\w+):-").Any(m => m.Groups[1].Value != variable);
            if (host == mine.Host && container == mine.Container && !foreign && !seen)
            {
                seen = true;
                continue;
            }
            f.Add("tests/compose.yaml " + service + " publishes a second port mapping `" + entry + "` besides "
                + mine.Host + ":" + mine.Container + (host is null ? " (its form cannot be read)" : ""));
        }
    }

    private static IEnumerable<string> PortEntries(string block)
    {
        var lines = block.Split('\n');
        var at = Array.FindIndex(lines, l => l.TrimStart().StartsWith("ports:", StringComparison.Ordinal));
        if (at < 0) yield break;
        var inline = lines[at].Trim()["ports:".Length..].Trim();
        if (inline.StartsWith('['))
        {
            foreach (var item in inline.Trim('[', ']').Split(',', StringSplitOptions.RemoveEmptyEntries))
                yield return Unquoted(item);
            yield break;
        }
        foreach (var raw in lines[(at + 1)..])
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (!line.StartsWith("- ", StringComparison.Ordinal)) yield break;
            var entry = line[2..].Trim();
            var comment = entry.IndexOf(" #", StringComparison.Ordinal);
            yield return Unquoted(comment >= 0 ? entry[..comment] : entry);
        }
    }

    private static string Unquoted(string v)
    {
        var t = v.Trim();
        return t.Length >= 2 && t[0] == t[^1] && t[0] is '"' or '\'' ? t[1..^1] : t;
    }

    // (host, container) of `[ip:][host:]container[/proto]` after a variable default `${NAME:-x}` is replaced by x;
    // (null, null) for a long-form mapping or anything else that is not a short entry.
    private static (string? Host, string? Container) PortOf(string entry)
    {
        var plain = Regex.Replace(entry, @"\$\{\w+:-([^}]*)\}", "$1", Opt);
        var parts = plain.Split('/')[0].Split(':');
        if (parts.Any(p => p.Length == 0 || !p.All(c => char.IsAsciiDigit(c) || c is '-' or '.')))
            return (null, null);
        return parts.Length switch
        {
            1 => ("", parts[0]),
            2 => (parts[0], parts[1]),
            3 => (parts[1], parts[2]),
            _ => (null, null),
        };
    }

    // The rules of a further server: postgres-ext has the first server's major, postgres-18 has major 18 and not the
    // first server's (its on/off case needs a server below 19); both map container port 5432 and publish a host port
    // that no server judged before publishes. Null where a line of the server is missing (already reported).
    private static (string Major, string Port)? OfficialJudge(Official server, (Match? Image, Match? Port) lines,
        string testMajor, (string Name, string Port)[] others, List<string> f)
    {
        if (lines.Image is null || lines.Port is null) return null;
        var (major, host) = (lines.Image.Groups["major"].Value, lines.Port.Groups["host"].Value);
        var want = server.FixedMajor ?? testMajor;
        var prefix = "the " + server.Service + " image major " + major;
        if (major != want)
            f.Add(server.FixedMajor is null ? prefix + " differs from the tests image major " + testMajor
                : prefix + " is not " + want);
        if (server.FixedMajor is not null && major == testMajor)
            f.Add(prefix + " equals the tests image major (it must differ)");
        if (lines.Port.Groups["container"].Value != "5432")
            f.Add("tests/compose.yaml " + server.Service + " maps its host port to container port "
                + lines.Port.Groups["container"].Value + ", not 5432");
        foreach (var other in others.Where(o => o.Port == host))
            f.Add("the " + server.Service + " server and the " + other.Name + " server share the host port " + host);
        return (major, host);
    }

    private static void Repetitions(IReadOnlyDictionary<string, string> t, (string Major, string Test, string Demo) v,
        (Official Server, (string Major, string Port)? Read)[] officials, List<string> f)
    {
        string[] all = [.. Paths];
        var rules = new List<(Regex Pattern, string Source, string Meaning, string[] Files)>
        {
            (Major, v.Major, "the PostgreSQL major", all.Where(p => p != ".github/workflows/ci.yml").ToArray()),
            (TestUse, v.Test, "the host port of the test server",
                all.Where(p => p is not ("demo/compose.yaml" or "demo/README.md")).ToArray()),
            (DemoUse, v.Demo, "the host port of the demo server", all),
            (DemoProse, v.Demo, "the host port of the demo server (written in prose)", all),
            (TestProse, v.Test, "the host port of the test server (written in prose)", all),
        };
        foreach (var (server, read) in officials.Where(o => o.Read is not null))
        {
            var (major, port) = read!.Value;
            rules.Add((server.MajorUse, major, "the " + server.Service + " image major", all));
            rules.Add((server.PortUse, port, "the host port of the " + server.Service + " server", all));
            rules.Add((server.PortProse, port,
                "the host port of the " + server.Service + " server (written in prose)", all));
        }
        foreach (var (pattern, source, meaning, files) in rules)
            foreach (var file in files)
                foreach (var said in pattern.Matches(t[file]).Select(m => Said(m)))
                    if (said != source)
                        f.Add(file + " says " + meaning + " is " + said + ", the compose file says " + source);
    }

    // The text of the first capture group of the match that took part in it (GroupCollection implements several
    // IEnumerable<T> and so takes no LINQ call without a Cast).
    private static string Said(Match m) => m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;

    // ---- self-test ----

    private static Dictionary<string, string> Good() => new()
    {
        [".github/workflows/ci.yml"] =
            "      ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres\n"
            + "      ORMLITE_TEST_POSTGRES_EXT: Host=127.0.0.1;Port=55434;Username=postgres\n"
            + "      ORMLITE_TEST_POSTGRES_18: Host=127.0.0.1;Port=55435;Username=postgres\n"
            + "      ORMLITE_AOT_POSTGRES: Host=127.0.0.1;Port=55433;Username=postgres\n"
            + "      OrmLite__Port: \"55432\"\n",
        ["tests/compose.yaml"] =
            "# ORMLITE_TEST_POSTGRES='Host=127.0.0.1;Port=55433;Username=postgres',\n"
            + "# ORMLITE_TEST_PG_PORT (55433, the host port)\n"
            + "# ORMLITE_TEST_POSTGRES_EXT='Host=127.0.0.1;Port=55434;Username=postgres', postgres:19-alpine,\n"
            + "# ORMLITE_TEST_PG_EXT_PORT (55434, the host port; the demo has 55432, the first server 55433)\n"
            + "# ORMLITE_TEST_POSTGRES_18='Host=127.0.0.1;Port=55435;Username=postgres', "
            + "postgres-18 runs postgres:18-alpine,\n"
            + "# ORMLITE_TEST_PG_18_PORT (55435, the host port)\n"
            + "# (the demo has 55432, the first server 55433, postgres-ext\n"
            + "# 55434; postgres-18 publishes its host port 55435)\n"
            + "# The server starts with max_prepared_transactions=8 (a comment is no setting).\n"
            + "services:\n  before:\n    command: [\"-c\", \"max_prepared_transactions=4\"]\n"
            + "  postgres:\n"
            + "    image: ${ORMLITE_TEST_PG_IMAGE:-neemle/pg.lite:19}\n"
            + "    command: [\"-c\", \"max_prepared_transactions=8\"]\n    ports:\n"
            + "      - \"127.0.0.1:${ORMLITE_TEST_PG_PORT:-55433}:5432\"\n"
            + "  postgres-ext:\n"
            + "    image: ${ORMLITE_TEST_PG_EXT_IMAGE:-postgres:19-alpine}\n"
            + "    ports:\n"
            + "      - \"127.0.0.1:${ORMLITE_TEST_PG_EXT_PORT:-55434}:5432\"\n"
            + "  postgres-18:\n"
            + "    image: ${ORMLITE_TEST_PG_18_IMAGE:-postgres:18-alpine}\n"
            + "    ports:\n"
            + "      - \"127.0.0.1:${ORMLITE_TEST_PG_18_PORT:-55435}:5432\"\n"
            + "  after:\n    command: [\"-c\", \"max_prepared_transactions=2\"]\n",
        ["demo/compose.yaml"] = "    image: neemle/pg.lite:19\n    ports:\n      - \"127.0.0.1:55432:5432\"\n",
        ["docs/development.md"] =
            "the `neemle/pg.lite:19` image, `ORMLITE_TEST_PG_PORT`, default 55433,\n"
            + "'Host=127.0.0.1;Port=55433;Username=postgres'\n"
            + "the `postgres:19-alpine` image, `ORMLITE_TEST_PG_EXT_PORT`, default 55434,\n"
            + "ORMLITE_TEST_POSTGRES_EXT='Host=127.0.0.1;Port=55434;Username=postgres'\n"
            + "`postgres-18` runs the `postgres:18-alpine` image, `ORMLITE_TEST_PG_18_PORT`, default 55435,\n"
            + "ORMLITE_TEST_POSTGRES_18='Host=127.0.0.1;Port=55435;Username=postgres'\n"
            + "published on 127.0.0.1:55432\n"
            + "(the demo's\n55432, the first server's 55433 and the one of postgres-ext)\n",
        ["demo/README.md"] = "neemle/pg.lite:19 OrmLite__Port=55432 published on 127.0.0.1:55432 only\n",
        ["CHANGELOG.md"] =
            "- `postgres-ext` runs `postgres:19-alpine`, on 127.0.0.1 only at host port 55434.\n"
            + "- `postgres-18` runs `postgres:18-alpine`, on 127.0.0.1 only at host port 55435.\n",
    };

    private static readonly (string Name, string File, string A, string B, string Expect)[] Cases =
    [
        ("ci test port drifts", ".github/workflows/ci.yml", "Port=55433", "Port=55434", "the test server is 55434"),
        ("ci demo port drifts", ".github/workflows/ci.yml", "\"55432\"", "\"55440\"", "the demo server is 55440"),
        ("tests default port moves", "tests/compose.yaml", "-55433}", "-55440}", "the compose file says 55440"),
        // The operand is unique to the first server and the Expect names the tests file without the postgres-ext word:
        // `}:5432` is also on the second server's line, whose message ends in the same words (the first server's own
        // rule had no row of its own, ORML-440 verification M1).
        ("tests container port", "tests/compose.yaml", "PG_PORT:-55433}:5432", "PG_PORT:-55433}:5433",
            "tests/compose.yaml maps its host port to container port 5433, not 5432"),
        ("demo container port", "demo/compose.yaml", ":5432\"", ":5433\"", "container port 5433, not 5432"),
        ("demo image major", "demo/compose.yaml", "pg.lite:19", "pg.lite:18", "differs from the tests image major 19"),
        ("readme image major", "docs/development.md", "pg.lite:19", "pg.lite:18", "docs/development.md says the PostgreSQL major is 18"),
        ("demo readme image major", "demo/README.md", "pg.lite:19", "pg.lite:20", "demo/README.md says the PostgreSQL"),
        ("readme test port", "docs/development.md", "Port=55433", "Port=5433", "docs/development.md says the host port of the test"),
        ("development demo port", "docs/development.md", "127.0.0.1:55432", "127.0.0.1:5432", "the demo server is 5432"),
        ("demo readme loopback port", "demo/README.md", "1:55432", "1:55499", "the demo server is 55499"),
        ("same host port", "demo/compose.yaml", "1:55432", "1:55433", "publish the same host port 55433"),
        ("no test port variable", "tests/compose.yaml", "ORMLITE_TEST_PG_PORT", "OTHER", "has no loopback port line"),
        ("no prepared transactions setting", "tests/compose.yaml", "    command: [\"-c\", \"max_prepared_transactions=8\"]\n", "",
            "has no postgres command argument max_prepared_transactions"),
        ("the setting only on a service before postgres", "tests/compose.yaml",
            "    command: [\"-c\", \"max_prepared_transactions=8\"]\n", "    command: [\"-c\", \"work_mem=4MB\"]\n",
            "a command of another service does not count"),
        ("the setting only on a service after postgres", "tests/compose.yaml",
            "\"max_prepared_transactions=8\"]", "\"max_connections=50\"]", "on the postgres service"),
        ("no postgres service", "tests/compose.yaml", "  postgres:\n", "  db:\n", "has no postgres service"),
        ("prepared transactions disabled", "tests/compose.yaml", "max_prepared_transactions=8\"]", "max_prepared_transactions=0\"]",
            "has no postgres command argument max_prepared_transactions"),
        ("no demo image", "demo/compose.yaml", "image: neemle", "image: other", "demo/compose.yaml has no image line"),
        ("ext image major differs", "tests/compose.yaml", "postgres:19-alpine", "postgres:18-alpine",
            "the postgres-ext image major 18 differs from the tests image major 19"),
        ("ext port equals the main port", "tests/compose.yaml", "-55434}", "-55433}",
            "the postgres-ext server and the tests server share the host port 55433"),
        ("ext port equals the demo port", "tests/compose.yaml", "-55434}", "-55432}",
            "the postgres-ext server and the demo server share the host port 55432"),
        ("ext container port", "tests/compose.yaml", "EXT_PORT:-55434}:5432", "EXT_PORT:-55434}:5433",
            "postgres-ext maps its host port to container port 5433, not 5432"),
        ("ext port drifts in ci", ".github/workflows/ci.yml", "Port=55434", "Port=55440",
            "ci.yml says the host port of the postgres-ext server is 55440"),
        ("ext port drifts in the docs", "docs/development.md", "Port=55434", "Port=5434",
            "docs/development.md says the host port of the postgres-ext server is 5434"),
        ("ext port default drifts in the docs", "docs/development.md", "default 55434", "default 5434",
            "docs/development.md says the host port of the postgres-ext server is 5434"),
        ("ext port drifts in the compose header", "tests/compose.yaml", "Port=55434", "Port=55440",
            "tests/compose.yaml says the host port of the postgres-ext server is 55440"),
        ("ext image major drifts in the docs", "docs/development.md", "postgres:19-alpine", "postgres:18-alpine",
            "docs/development.md says the postgres-ext image major is 18"),
        ("ext port variable removed", "tests/compose.yaml", "ORMLITE_TEST_PG_EXT_PORT", "OTHER",
            "has no postgres-ext loopback port line"),
        ("ext image variable removed", "tests/compose.yaml", "ORMLITE_TEST_PG_EXT_IMAGE", "OTHER",
            "has no postgres-ext image line with an image default"),
        ("ext image without the alpine variant", "tests/compose.yaml", "-alpine}", "}",
            "has no postgres-ext image line with an image default"),
        ("no postgres-ext service", "tests/compose.yaml", "  postgres-ext:\n", "  other-ext:\n",
            "has no postgres-ext service"),
        ("ext connection variable name removed from ci", ".github/workflows/ci.yml", "ORMLITE_TEST_POSTGRES_EXT",
            "OTHER", "ci.yml says the host port of the test server is 55434"),
        ("main port drifts on the test variable line", ".github/workflows/ci.yml",
            "ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55433", "ORMLITE_TEST_POSTGRES: Host=127.0.0.1;Port=55440",
            "ci.yml says the host port of the test server is 55440"),
        ("main port drifts on the aot variable line", ".github/workflows/ci.yml",
            "ORMLITE_AOT_POSTGRES: Host=127.0.0.1;Port=55433", "ORMLITE_AOT_POSTGRES: Host=127.0.0.1;Port=55440",
            "ci.yml says the host port of the test server is 55440"),
        ("main port drifts in the compose header", "tests/compose.yaml",
            "ORMLITE_TEST_POSTGRES='Host=127.0.0.1;Port=55433", "ORMLITE_TEST_POSTGRES='Host=127.0.0.1;Port=55440",
            "tests/compose.yaml says the host port of the test server is 55440"),
        ("ext second ports line, flow style",
            "tests/compose.yaml",
            "ports:\n      - \"127.0.0.1:${ORMLITE_TEST_PG_EXT_PORT:-55434}:5432\"\n",
            "ports: [\"127.0.0.1:${ORMLITE_TEST_PG_EXT_PORT:-55434}:5432\", \"55433:5432\"]\n",
            "postgres-ext publishes a second port mapping `55433:5432` besides 55434:5432"),
        ("ext second ports line, double-quoted variable form reuses the main port", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - \"127.0.0.1:${ORMLITE_TEST_PG_EXT_PORT:-55433}:5432\"\n",
            "postgres-ext publishes a second port mapping `127.0.0.1:${ORMLITE_TEST_PG_EXT_PORT:-55433}:5432`"),
        ("ext second ports line, single-quoted loopback reuses the main port", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - '127.0.0.1:55433:5432'\n",
            "postgres-ext publishes a second port mapping `127.0.0.1:55433:5432`"),
        ("ext second ports line, double-quoted loopback reuses the demo port", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - \"127.0.0.1:55432:5432\"\n",
            "postgres-ext publishes a second port mapping `127.0.0.1:55432:5432`"),
        ("ext second ports line, host and container only", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - \"55433:5432\"\n",
            "postgres-ext publishes a second port mapping `55433:5432`"),
        ("ext second ports line, on every interface", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - \"0.0.0.0:55433:5432\"\n",
            "postgres-ext publishes a second port mapping `0.0.0.0:55433:5432`"),
        ("ext second ports line, unquoted", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - 127.0.0.1:55433:5432\n",
            "postgres-ext publishes a second port mapping `127.0.0.1:55433:5432`"),
        ("ext second ports line, same host, another container port", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - \"127.0.0.1:55434:5433\"\n",
            "postgres-ext publishes a second port mapping `127.0.0.1:55434:5433`"),
        ("ext second ports line, container port only", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - \"5432\"\n",
            "postgres-ext publishes a second port mapping `5432`"),
        ("ext second ports line, a range", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - \"55434-55435:5432\"\n",
            "postgres-ext publishes a second port mapping `55434-55435:5432`"),
        ("ext second ports line, long form", "tests/compose.yaml",
            "EXT_PORT:-55434}:5432\"\n",
            "EXT_PORT:-55434}:5432\"\n      - target: 5432\n",
            "postgres-ext publishes a second port mapping `target: 5432` besides 55434:5432 (its form "
            + "cannot be read)"),
        ("main second ports line, single-quoted loopback reuses the demo port", "tests/compose.yaml",
            "PG_PORT:-55433}:5432\"\n",
            "PG_PORT:-55433}:5432\"\n      - '127.0.0.1:55432:5432'\n",
            "postgres publishes a second port mapping `127.0.0.1:55432:5432`"),
        ("main second ports line, another container port", "tests/compose.yaml",
            "PG_PORT:-55433}:5432\"\n",
            "PG_PORT:-55433}:5432\"\n      - \"127.0.0.1:55433:5433\"\n",
            "postgres publishes a second port mapping `127.0.0.1:55433:5433`"),
        ("main second ports line, host and container only", "tests/compose.yaml",
            "PG_PORT:-55433}:5432\"\n",
            "PG_PORT:-55433}:5432\"\n      - \"55432:5432\"\n",
            "postgres publishes a second port mapping `55432:5432`"),
        ("demo port in prose drifts in the compose header", "tests/compose.yaml",
            "the demo has 55432",
            "the demo has 55440",
            "tests/compose.yaml says the host port of the demo server (written in prose) is 55440"),
        ("first server port in prose drifts in the compose header", "tests/compose.yaml",
            "the first server 55433",
            "the first server 55440",
            "tests/compose.yaml says the host port of the test server (written in prose) is 55440"),
        ("demo port in prose drifts across a line break in the docs", "docs/development.md",
            "the demo's\n55432",
            "the demo's\n55440",
            "docs/development.md says the host port of the demo server (written in prose) is 55440"),
        ("first server port in prose drifts in the docs", "docs/development.md",
            "first server's 55433",
            "first server's 55440",
            "docs/development.md says the host port of the test server (written in prose) is 55440"),
        ("the ext port spelled as a loopback address is read as the demo port", "docs/development.md",
            "published on 127.0.0.1:55432\n", "published on 127.0.0.1:55432\nand 127.0.0.1:55434\n",
            "docs/development.md says the host port of the demo server is 55434"),
    ];

    // The rows of the third server and of the review of its guard live in scripts/fixtures/compose-coherence/rows.txt
    // (the class would pass its size limit otherwise): name ~ file ~ operand a ~ operand b ~ expected failure, an empty
    // expectation being a positive control, a line that ends in a backslash continuing on the next one.
    private static List<(string Name, string File, string A, string B, string Expect)> FileRows()
    {
        var path = Path.Combine(Root(), "scripts", "fixtures", "compose-coherence", "rows.txt");
        var rows = new List<string>();
        foreach (var line in File.ReadAllLines(path).Where(l => l.Trim().Length > 0 && !l.StartsWith('#')))
            if (rows.Count > 0 && rows[^1].EndsWith('\\')) rows[^1] = rows[^1][..^1] + line.TrimStart();
            else rows.Add(line);
        return [.. rows.Select(r => r.Split('~')).Select(p => (p[0], p[1], Unescaped(p[2]), Unescaped(p[3]), p[4]))];
    }

    private static string Unescaped(string text) => text.Replace("\\n", "\n").Replace("{T}", "~");

    private static bool Holds((string Name, string File, string A, string B, string Expect) c)
    {
        var texts = Good();
        var before = texts[c.File];
        texts[c.File] = before.Replace(c.A, c.B, StringComparison.Ordinal);
        var fails = Judge(texts);
        var ok = texts[c.File] != before
            && (c.Expect.Length == 0
                ? fails.Count == 0 : fails.Any(m => m.Contains(c.Expect, StringComparison.Ordinal)));
        if (!ok)
            Console.Error.WriteLine("SELF-TEST FAIL: " + c.Name + ": expected `" + c.Expect + "`, got: "
                + (texts[c.File] == before ? "the edit did not apply"
                    : fails.Count == 0 ? "none" : string.Join(" | ", fails)));
        return ok;
    }

    private static int SelfTest()
    {
        var good = Judge(Good());
        if (good.Count > 0) Console.Error.WriteLine("SELF-TEST FAIL: fixture refused: " + string.Join(" | ", good));
        var cases = Cases.Concat(FileRows()).ToList();
        var duplicates = cases.GroupBy(c => c.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        foreach (var name in duplicates) Console.Error.WriteLine("SELF-TEST FAIL: two rows are named `" + name + "`");
        var failed = cases.Count(c => !Holds(c)) + duplicates.Count + (good.Count > 0 ? 1 : 0);
        Console.WriteLine("self-test: 1 passing fixture and " + cases.Count + " mutated cases, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }
}
