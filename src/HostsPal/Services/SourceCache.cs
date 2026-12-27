using System.Text;
using HostsPal.Infrastructure;

namespace HostsPal.Services;

/// <summary>
/// Normalized names per source (cache\&lt;id&gt;.txt): allows merging offline, and a failed download
/// never removes active blocks.
/// </summary>
public static class SourceCache
{
    private static string PathFor(string id) => Path.Combine(AppPaths.CacheDir, id + ".txt");

    public static bool Exists(string id) => File.Exists(PathFor(id));

    public static void Write(string id, IEnumerable<string> hosts)
    {
        Directory.CreateDirectory(AppPaths.CacheDir);
        var path = PathFor(id);
        var tmp = path + ".tmp";
        File.WriteAllLines(tmp, hosts, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    public static IEnumerable<string> Read(string id)
    {
        var path = PathFor(id);
        return File.Exists(path) ? File.ReadLines(path) : Enumerable.Empty<string>();
    }

    public static int Count(string id) => Exists(id) ? Read(id).Count(l => l.Length > 0) : 0;

    public static void Delete(string id)
    {
        try { File.Delete(PathFor(id)); } catch { /* ignorieren */ }
    }
}
