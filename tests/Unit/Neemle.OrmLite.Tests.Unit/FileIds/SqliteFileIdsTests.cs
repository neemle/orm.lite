using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// The registry rules of ORML-446 (AC5) over a fake file system: which name a name settles to as the files appear,
// disappear and are replaced. A "source" below is one Settle call whose answer is kept: the real data source fixes its
// key at its first use and never asks again. Every expectation is written from the rules, not read from the code.
public sealed class SqliteFileIdsTests
{
    private const string A = "/db/a.db";

    private const string L = "/db/link.db";

    private static FileId One => FakeFileIdProbe.Id(100);

    private static FileId Two => FakeFileIdProbe.Id(200);

    [Fact(DisplayName = "a file reached by one name settles to that name")]
    public void One_name_settles_to_itself()
    {
        var ids = new SqliteFileIds(new FakeFileIdProbe().Put(A, One));

        Assert.Equal(A, ids.Settle(A));
        Assert.Equal(A, ids.Settle(A));
        Assert.Equal(1, ids.Count);
    }

    [Fact(DisplayName = "two names of one existing file settle to the first name seen, in either order")]
    public void Hard_links_share_the_first_name_seen()
    {
        var forward = new SqliteFileIds(new FakeFileIdProbe().Put(A, One).Put(L, One));
        var backward = new SqliteFileIds(new FakeFileIdProbe().Put(A, One).Put(L, One));

        Assert.Equal((A, A), (forward.Settle(A), forward.Settle(L)));
        Assert.Equal((L, L), (backward.Settle(L), backward.Settle(A)));
    }

    [Fact(DisplayName = "two different files never share a key")]
    public void Different_files_stay_apart()
    {
        var ids = new SqliteFileIds(new FakeFileIdProbe().Put(A, One).Put(L, Two));

        Assert.Equal((A, L), (ids.Settle(A), ids.Settle(L)));
    }

    [Fact(DisplayName = "the same inode number on two devices is two files")]
    public void The_volume_is_part_of_the_id()
    {
        var ids = new SqliteFileIds(
            new FakeFileIdProbe().Put(A, FakeFileIdProbe.Id(100, 1)).Put(L, FakeFileIdProbe.Id(100, 2)));

        Assert.Equal((A, L), (ids.Settle(A), ids.Settle(L)));
    }

    [Fact(DisplayName = "a name with no file keeps its own name, the very string, and waits")]
    public void A_missing_file_keeps_its_path_key()
    {
        var ids = new SqliteFileIds(new FakeFileIdProbe());
        var name = new string(A.AsSpan());

        Assert.Same(name, ids.Settle(name));
        Assert.True(ids.IsAwaiting(name));
        Assert.Equal(0, ids.Count);
    }

    [Fact(DisplayName = "a name settled twice before its file exists waits once")]
    public void A_waiting_name_is_listed_once()
    {
        var ids = new SqliteFileIds(new FakeFileIdProbe());

        ids.Settle(A);
        ids.Settle(A);

        Assert.Equal(1, ids.Awaiting);
    }

    [Fact(DisplayName = "one spelling gives one key before and after its file appears")]
    public void One_spelling_one_key_across_the_creation()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        var before = ids.Settle(A);

        files.Put(A, One);
        var after = ids.Settle(A);

        Assert.Equal((A, A), (before, after));
        Assert.False(ids.IsAwaiting(A));
    }

    [Fact(DisplayName = "a name keyed before its file existed is the representative ahead of a link settled after " +
        "the file appeared")]
    public void A_waiting_name_wins_over_a_later_alias()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        Assert.Equal(A, ids.Settle(A));

        files.Put(A, One).Put(L, One);

        Assert.Equal(A, ids.Settle(L));
        Assert.Equal(1, ids.Count);
        Assert.False(ids.IsAwaiting(A));
    }

    [Fact(DisplayName = "a link seen first stays the representative of a name that is a link to it and settles later")]
    public void The_link_seen_first_is_the_representative()
    {
        var files = new FakeFileIdProbe().Put(L, One);
        var ids = new SqliteFileIds(files);
        Assert.Equal(L, ids.Settle(L));

        files.Put(A, One);

        Assert.Equal(L, ids.Settle(A));
    }

    [Fact(DisplayName = "R1: two names keyed before their file existed keep two keys for those sources for life, " +
        "and the next sources converge on the older one")]
    public void R1_two_names_keyed_before_the_file_existed()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        var (first, second) = (ids.Settle(A), ids.Settle(L));
        files.Put(A, One).Put(L, One);

        var (laterFirst, laterSecond) = (ids.Settle(A), ids.Settle(L));

        Assert.Equal((A, L), (first, second));
        Assert.Equal((A, A), (laterFirst, laterSecond));
    }

    [Fact(DisplayName = "R2: when the representative is replaced by another file while an alias still reaches the " +
        "old one, keyed sources keep it and a later first use on the alias gets the alias")]
    public void R2_the_representative_is_replaced_under_an_alias()
    {
        var files = new FakeFileIdProbe().Put(A, One).Put(L, One);
        var ids = new SqliteFileIds(files);
        var (onA, onL) = (ids.Settle(A), ids.Settle(L));
        files.Put(A, Two);

        var laterOnL = ids.Settle(L);
        var laterOnA = ids.Settle(A);

        Assert.Equal((A, A), (onA, onL));
        Assert.Equal(L, laterOnL);
        Assert.Equal(A, laterOnA);
        Assert.NotEqual(onL, laterOnL);
    }

    [Fact(DisplayName = "an inode number that a deleted file left to another file never merges the two")]
    public void A_reused_id_does_not_merge_two_files()
    {
        var files = new FakeFileIdProbe().Put(A, One);
        var ids = new SqliteFileIds(files);
        Assert.Equal(A, ids.Settle(A));
        files.Remove(A).Put(L, One);

        Assert.Equal(L, ids.Settle(L));
    }

    [Fact(DisplayName = "a representative whose file now has another id is replaced, and a third name of the new " +
        "file then joins the replacement")]
    public void A_stale_representative_is_replaced()
    {
        var files = new FakeFileIdProbe().Put(A, One);
        var ids = new SqliteFileIds(files);
        Assert.Equal(A, ids.Settle(A));
        files.Put(A, Two).Put(L, One).Put("/db/third.db", One);

        Assert.Equal(L, ids.Settle(L));
        Assert.Equal(L, ids.Settle("/db/third.db"));
    }

    [Fact(DisplayName = "a waiting name whose file now carries the id a stale representative left replaces it, and a " +
        "later link of that file joins the waiting name")]
    public void A_waiting_name_replaces_a_stale_representative()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        Assert.Equal(L, ids.Settle(L));
        files.Put(A, One);
        Assert.Equal(A, ids.Settle(A));
        files.Remove(A).Put(L, One).Put("/db/other.db", Two);

        Assert.Equal("/db/other.db", ids.Settle("/db/other.db"));
        files.Put("/db/later.db", One);

        Assert.Equal(L, ids.Settle("/db/later.db"));
    }

    [Fact(DisplayName = "a deleted representative is replaced by the next name of that file")]
    public void A_deleted_representative_is_replaced()
    {
        var files = new FakeFileIdProbe().Put(A, One).Put(L, One);
        var ids = new SqliteFileIds(files);
        Assert.Equal(A, ids.Settle(A));
        files.Remove(A);

        Assert.Equal(L, ids.Settle(L));
    }

    [Fact(DisplayName = "the sweep removes the representatives that no longer reach their file and keeps the others")]
    public void The_sweep_removes_stale_entries()
    {
        var files = new FakeFileIdProbe().Put(A, One).Put(L, Two);
        var ids = new SqliteFileIds(files);
        ids.Settle(A);
        ids.Settle(L);
        files.Remove(A);

        Assert.Equal(1, ids.Sweep());
        Assert.Equal(1, ids.Count);
        Assert.Equal(0, ids.Sweep());
    }

    [Fact(DisplayName = "the registry sweeps by itself once it holds the minimum, so stale entries do not pile up")]
    public void The_registry_sweeps_on_its_own()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        for (var i = 0; i < SqliteFileIds.SweepMinimum - 1; i++)
        {
            files.Put("/db/" + i, FakeFileIdProbe.Id((ulong)i + 1));
            ids.Settle("/db/" + i);
        }
        for (var i = 0; i < SqliteFileIds.SweepMinimum - 1; i++) files.Remove("/db/" + i);

        files.Put("/db/last", FakeFileIdProbe.Id(99999));
        ids.Settle("/db/last");

        Assert.Equal(1, ids.Count);
    }

    [Fact(DisplayName = "a full waiting list drops the oldest name, which then behaves as a name never listed (R3)")]
    public void The_waiting_list_is_bounded()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        for (var i = 0; i <= SqliteFileIds.MaxAwaiting; i++) ids.Settle("/wait/" + i);

        Assert.Equal(SqliteFileIds.MaxAwaiting, ids.Awaiting);
        Assert.False(ids.IsAwaiting("/wait/0"));
        Assert.True(ids.IsAwaiting("/wait/1"));
        files.Put("/wait/0", One).Put("/wait/0-link", One).Put("/wait/1", Two).Put("/wait/1-link", Two);
        Assert.Equal("/wait/0-link", ids.Settle("/wait/0-link"));
        Assert.Equal("/wait/1", ids.Settle("/wait/1-link"));
    }

    [Fact(DisplayName = "a settle that finds no file for a name does not read the names that wait")]
    public void A_missing_file_reads_one_path()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        ids.Settle(A);
        var before = files.Reads;

        ids.Settle(L);

        Assert.Equal(1, files.Reads - before);
    }

    [Fact(DisplayName = "settling one name again, in a row and from two threads, gives one answer and one entry")]
    public void Settle_is_idempotent()
    {
        var files = new FakeFileIdProbe().Put(A, One).Put(L, One);
        var ids = new SqliteFileIds(files);

        var results = Enumerable.Range(0, 64).AsParallel().WithDegreeOfParallelism(8)
            .Select(_ => ids.Settle(L)).ToArray();

        Assert.All(results, answer => Assert.Equal(L, answer));
        Assert.Equal(1, ids.Count);
        Assert.Equal(L, ids.Settle(L));
    }

    [Fact(DisplayName = "two threads that settle the first use of two names of one file agree on one representative")]
    public async Task Racers_agree()
    {
        for (var round = 0; round < 200; round++)
        {
            var ids = new SqliteFileIds(new FakeFileIdProbe().Put(A, One).Put(L, One));
            using var barrier = new Barrier(2);
            string Race(string name)
            {
                barrier.SignalAndWait();
                return ids.Settle(name);
            }

            var first = Task.Run(() => Race(A));
            var second = Task.Run(() => Race(L));

            Assert.Equal(await first, await second);
            Assert.Equal(1, ids.Count);
        }
    }

    [Fact(DisplayName = "no file-system read happens under the lock of the waiting list: a read that blocks does " +
        "not stop another settle")]
    public async Task No_read_runs_under_the_lock()
    {
        var files = new FakeFileIdProbe().Put(L, One);
        var ids = new SqliteFileIds(files);
        ids.Settle(A);
        files.Put(A, Two);
        using var inRead = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        files.OnRead = name =>
        {
            if (name != A) return;
            inRead.Set();
            release.Wait(TimeSpan.FromSeconds(20));
        };
        var blocked = Task.Run(() => ids.Settle(L));
        Assert.True(inRead.Wait(TimeSpan.FromSeconds(20)));

        var other = Task.Run(() => ids.Settle("/db/never-existed.db"));
        var finished = await Task.WhenAny(other, Task.Delay(TimeSpan.FromSeconds(10))) == other;
        release.Set();

        Assert.True(finished);
        Assert.Equal(L, await blocked);
    }

    // ---- ORML-446 verification delta: the rows that kill the surviving mutants, and the residual R6 ----

    [Fact(DisplayName = "two ids that differ only in the high half of the file number are two files")]
    public void The_high_half_of_the_id_is_part_of_the_id()
    {
        var ids = new SqliteFileIds(new FakeFileIdProbe()
            .Put(A, new FileId(1, 1, 100)).Put(L, new FileId(1, 2, 100)));

        Assert.Equal((A, L), (ids.Settle(A), ids.Settle(L)));
        Assert.Equal(2, ids.Count);
    }

    [Fact(DisplayName = "a replacement that lost a race is not written over the winner's: the loser takes the winner " +
        "and a later name joins it")]
    public void A_lost_replacement_race_takes_the_winner()
    {
        const string racer = "/db/racer.db";
        const string after = "/db/after.db";
        var files = new FakeFileIdProbe().Put(A, One);
        var ids = new SqliteFileIds(files);
        Assert.Equal(A, ids.Settle(A));
        files.Put(A, Two).Put(L, One).Put(racer, One).Put(after, One);
        var raced = false;
        string? winner = null;
        files.OnRead = name =>
        {
            if (name != A || raced) return;
            raced = true;
            winner = ids.Settle(racer);
        };

        var loser = ids.Settle(L);

        Assert.True(raced);
        Assert.Equal(racer, winner);
        Assert.Equal(racer, loser);
        Assert.Equal(racer, ids.Settle(after));
    }

    [Fact(DisplayName = "after a sweep that finds every entry live the next sweep waits for twice as many entries")]
    public void The_sweep_threshold_doubles_over_the_survivors()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        for (var i = 0; i < SqliteFileIds.SweepMinimum; i++)
        {
            files.Put("/db/" + i, FakeFileIdProbe.Id((ulong)i + 1));
            ids.Settle("/db/" + i);
        }

        for (var i = SqliteFileIds.SweepMinimum; i < (2 * SqliteFileIds.SweepMinimum) - 1; i++)
        {
            files.Put("/db/" + i, FakeFileIdProbe.Id((ulong)i + 1));
            var before = files.Reads;
            ids.Settle("/db/" + i);
            Assert.Equal(1, files.Reads - before);
        }
    }

    [Fact(DisplayName = "a sweep lowers the count of the registry by what it removed, so the next automatic sweep " +
        "waits for the entries that are left")]
    public void A_sweep_lowers_the_count_by_what_it_removed()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        for (var i = 0; i < SqliteFileIds.SweepMinimum - 1; i++)
        {
            files.Put("/db/" + i, FakeFileIdProbe.Id((ulong)i + 1));
            ids.Settle("/db/" + i);
        }
        for (var i = 0; i < 200; i++) files.Remove("/db/" + i);
        Assert.Equal(200, ids.Sweep());

        for (var i = 0; i < 3; i++)
        {
            files.Put("/db/new" + i, FakeFileIdProbe.Id(10_000 + (ulong)i));
            var before = files.Reads;
            ids.Settle("/db/new" + i);
            Assert.Equal(1, files.Reads - before);
        }
    }

    [Fact(DisplayName = "R6: a representative whose re-read fails once is taken as replaced, so the next name of that " +
        "file keys itself, and a later name joins the new representative")]
    public void R6_a_failed_reread_of_the_representative_is_a_missed_merge()
    {
        var files = new FakeFileIdProbe().Put(A, One).Put(L, One);
        var ids = new SqliteFileIds(files);
        var onA = ids.Settle(A);
        files.FailNext(A);

        var onL = ids.Settle(L);
        var later = ids.Settle(A);

        Assert.Equal((A, L), (onA, onL));
        Assert.Equal(L, later);
        Assert.Equal(1, ids.Count);
    }

    [Fact(DisplayName = "R6: a name whose own read fails once keeps its path key and waits, and settles to the " +
        "representative at its next first use")]
    public void R6_a_failed_read_of_a_name_keeps_its_path_key()
    {
        var files = new FakeFileIdProbe().Put(A, One).Put(L, One);
        var ids = new SqliteFileIds(files);
        Assert.Equal(A, ids.Settle(A));
        files.FailNext(L);

        var failed = ids.Settle(L);
        var waiting = ids.IsAwaiting(L);
        var later = ids.Settle(L);

        Assert.Equal(L, failed);
        Assert.True(waiting);
        Assert.Equal(A, later);
        Assert.False(ids.IsAwaiting(L));
    }

    [Fact(DisplayName = "a host whose probe can read nothing keeps the path key and lists no name as waiting")]
    public void A_probe_that_cannot_read_lists_no_waiting_name()
    {
        var ids = new SqliteFileIds(NoFileIdProbe.Instance);
        var name = new string(A.AsSpan());

        Assert.Same(name, ids.Settle(name));
        Assert.Equal(0, ids.Awaiting);
        Assert.Equal(0, ids.Count);
    }

    [Fact(DisplayName = "a probe that its breaker switches off during the read lists no waiting name, and a probe " +
        "that is active lists it")]
    public void A_tripped_probe_lists_no_waiting_name()
    {
        var tripped = new SqliteFileIds(new LinuxFileIdProbe((_, _) => throw new DllNotFoundException()));
        var active = new SqliteFileIds(new FakeFileIdProbe());
        var inactive = new SqliteFileIds(new FakeFileIdProbe { Active = false });

        Assert.Equal(A, tripped.Settle(A));
        Assert.Equal(A, active.Settle(A));
        Assert.Equal(A, inactive.Settle(A));

        Assert.Equal((0, 1, 0), (tripped.Awaiting, active.Awaiting, inactive.Awaiting));
    }

    // ---- the cost of a first use, as the docs state it (ORML-446 delta 2): counted from the rules, not read from the code ----

    [Theory(DisplayName = "a first use on a file that exists reads the name, each waiting name that resolves onto a " +
        "registered file twice and the first name once: 2 x waiting + 2 reads")]
    [InlineData(1, 4)]
    [InlineData(3, 8)]
    public void The_cost_of_a_first_use_is_two_reads_per_waiting_name_plus_two(int waiting, int reads)
    {
        var files = new FakeFileIdProbe().Put(A, One);
        var ids = new SqliteFileIds(files);
        Assert.Equal(A, ids.Settle(A));
        for (var i = 0; i < waiting; i++) ids.Settle("/wait/" + i);
        for (var i = 0; i < waiting; i++) files.Put("/wait/" + i, One);
        files.Put(L, One);
        var before = files.Reads;

        Assert.Equal(A, ids.Settle(L));

        Assert.Equal(reads, files.Reads - before);
    }

    [Fact(DisplayName = "the call that registers the 256th file sweeps and reads every registered first name: 257 reads")]
    public void The_call_that_registers_the_256th_file_reads_every_first_name()
    {
        var files = new FakeFileIdProbe();
        var ids = new SqliteFileIds(files);
        for (var i = 0; i < SqliteFileIds.SweepMinimum - 1; i++)
        {
            files.Put("/db/" + i, FakeFileIdProbe.Id((ulong)i + 1));
            ids.Settle("/db/" + i);
        }
        files.Put("/db/last", FakeFileIdProbe.Id(99999));
        var before = files.Reads;

        ids.Settle("/db/last");

        Assert.Equal(SqliteFileIds.SweepMinimum + 1, files.Reads - before);
    }

    [Fact(DisplayName = "the capacity of the waiting list and the sweep minimum are 256, the number the docs state")]
    public void The_capacities_are_the_documented_256()
    {
        Assert.Equal(256, SqliteFileIds.MaxAwaiting);
        Assert.Equal(256, SqliteFileIds.SweepMinimum);
    }
}
