namespace Neemle.OrmLite.Tests.Integration.Sharding;

// The kernel's mount table read WITHOUT the library's parser (section 0.17): the mount that holds a directory is the
// line with the longest mount point that is a prefix of it. Only the first field (the mount id) and the type after " -
// " are read.
internal static class RawMountInfo
{
    internal static (ulong MountId, string Type)? Of(string directory)
    {
        if (!File.Exists("/proc/self/mountinfo")) return null;
        (ulong, string, int)? best = null;
        foreach (var line in File.ReadAllLines("/proc/self/mountinfo"))
        {
            var fields = line.Split(' ');
            var dash = Array.IndexOf(fields, "-");
            if (dash < 6) continue;
            var mountPoint = fields[4].Replace("\\040", " ");
            var covers = directory == mountPoint || directory.StartsWith(mountPoint.TrimEnd('/') + "/",
                StringComparison.Ordinal);
            if (covers && (best is null || mountPoint.Length >= best.Value.Item3))
                best = (ulong.Parse(fields[0]), fields[dash + 1], mountPoint.Length);
        }
        return best is null ? null : (best.Value.Item1, best.Value.Item2);
    }
}
