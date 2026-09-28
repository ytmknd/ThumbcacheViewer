namespace ThumbcacheViewer;

internal static class ThumbcacheFiles
{
    private const string IndexFileName = "thumbcache_idx.db";

    public static string[] GetFiles(string folder) =>
        Directory.GetFiles(folder, "thumbcache_*.db", SearchOption.TopDirectoryOnly)
            .Where(path => !string.Equals(Path.GetFileName(path), IndexFileName,
                StringComparison.OrdinalIgnoreCase))
            .ToArray();
}
