using System.Diagnostics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.FileIds;

// The real kernel against an independent observer (section 0.17): the narrow file-id read of the gate key is compared
// with the stat utility of GNU coreutils, whose device major and minor (%Hd, %Ld) and inode (%i) it prints itself, not
// with the kernel formula. It uses no SQLite and writes plain files under the scratch directory.
public sealed class FileIdKernelTests
{
    // Skipped, and reported as skipped, on a host without the Linux file-id read (the reason the runner shows).
    private const string LinuxOnly = "the hard-link facts need the Linux file-id read and the ln utility of the CI runner";

    private static string Stat(string format, string path)
    {
        using var stat = Process.Start(new ProcessStartInfo("stat", ["-c", format, path])
            { RedirectStandardOutput = true })!;
        var text = stat.StandardOutput.ReadToEnd().Trim();
        stat.WaitForExit();
        Assert.Equal(0, stat.ExitCode);
        return text;
    }

    private static void Link(string existing, string name)
    {
        using var ln = Process.Start(new ProcessStartInfo("ln", [existing, name]))!;
        ln.WaitForExit();
        Assert.Equal(0, ln.ExitCode);
    }

    private static FileId Expected(string path) => new(
        (ulong.Parse(Stat("%Hd", path)) << 32) | ulong.Parse(Stat("%Ld", path)), 0, ulong.Parse(Stat("%i", path)));

    [SkippableFact(DisplayName = "the file-id read agrees with stat on a real file and its hard link, gives one id to both " +
        "names and another to a different file")]
    public void File_id_agrees_with_stat()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), LinuxOnly);
        using var files = new SqliteFiles();
        var file = files.Path("one.db");
        File.WriteAllText(file, "x");
        var alias = files.Path("alias.db");
        Link(file, alias);
        var other = files.Path("other.db");
        File.WriteAllText(other, "y");
        var probe = new LinuxFileIdProbe(SqliteStatx.Query);

        var first = probe.Read(file);

        Assert.Equal(Expected(file), first);
        Assert.Equal(Expected(other), probe.Read(other));
        Assert.Equal(first, probe.Read(alias));
        Assert.NotEqual(first, probe.Read(other));
        Assert.Equal(Stat("%i", file), Stat("%i", alias));
        Assert.False(probe.Tripped);
    }

    [SkippableFact(DisplayName = "the file-id read gives nothing for a missing path, a directory and a symbolic link, and a " +
        "path that failed does not switch the probe off")]
    public void File_id_is_null_where_there_is_no_regular_file()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), LinuxOnly);
        using var files = new SqliteFiles();
        var file = files.Path("one.db");
        File.WriteAllText(file, "x");
        var symbolic = files.Path("symbolic.db");
        File.CreateSymbolicLink(symbolic, file);
        var probe = new LinuxFileIdProbe(SqliteStatx.Query);

        Assert.Null(probe.Read(files.Path("absent.db")));
        Assert.Null(probe.Read(files.Directory));
        Assert.Null(probe.Read(symbolic));
        Assert.Null(probe.Read(Path.Combine(file, "below-a-file")));
        Assert.Null(probe.Read(files.Path(new string('n', 300))));
        Assert.NotNull(probe.Read(file));
        Assert.False(probe.Tripped);
    }

    [SkippableFact(DisplayName = "the process-wide probe of this host is the statx probe on Linux and reads the same id")]
    public void The_process_probe_reads_on_linux()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), LinuxOnly);
        using var files = new SqliteFiles();
        var file = files.Path("one.db");
        File.WriteAllText(file, "x");

        Assert.IsType<LinuxFileIdProbe>(FileIdProbes.Current);
        Assert.Equal(Expected(file), FileIdProbes.Current.Read(file));
    }
}
