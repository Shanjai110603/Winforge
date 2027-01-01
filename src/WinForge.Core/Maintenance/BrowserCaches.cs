namespace WinForge.Core.Maintenance;

/// <summary>
/// Finds the web caches of every profile of the installed browsers. Only folders that hold
/// re-downloadable copies are listed: never cookies, history, passwords or offline site data.
/// </summary>
public static class BrowserCaches
{
    private static readonly (string Id, string Name, string UserData)[] ChromiumBrowsers =
    {
        ("edge_cache", "Microsoft Edge", @"Microsoft\Edge\User Data"),
        ("chrome_cache", "Google Chrome", @"Google\Chrome\User Data"),
        ("brave_cache", "Brave", @"BraveSoftware\Brave-Browser\User Data"),
        ("vivaldi_cache", "Vivaldi", @"Vivaldi\User Data")
    };

    private static readonly string[][] ChromiumCacheFolders =
    {
        new[] { "Cache", "Cache_Data" }, new[] { "Code Cache" }, new[] { "GPUCache" }
    };

    public static IEnumerable<JunkCategoryItem> Find(string localAppData)
    {
        foreach (var (id, name, userData) in ChromiumBrowsers)
        {
            var profiles = Subfolders(Combine(localAppData, userData.Split('\\')))
                .Where(p => File.Exists(Path.Combine(p, "Preferences")))
                .ToList();
            var caches = profiles
                .SelectMany(p => ChromiumCacheFolders.Select(c => Combine(p, c)))
                .Where(Directory.Exists)
                .ToList();
            if (caches.Count > 0) yield return Category(id, name, profiles.Count, caches);
        }

        var firefoxProfiles = Subfolders(Combine(localAppData, "Mozilla", "Firefox", "Profiles"));
        var firefoxCaches = firefoxProfiles.Select(p => Path.Combine(p, "cache2")).Where(Directory.Exists).ToList();
        if (firefoxCaches.Count > 0) yield return Category("firefox_cache", "Firefox", firefoxCaches.Count, firefoxCaches);
    }

    private static JunkCategoryItem Category(string id, string name, int profiles, List<string> paths) => new()
    {
        Id = id,
        Name = $"{name} Web Cache",
        Description = $"Saved copies of web pages and images in {profiles} profile{(profiles == 1 ? "" : "s")}. " +
                      "Passwords, history and sign-ins are not touched. Close the browser first, or files in use are skipped.",
        CategoryType = "Browser",
        TargetPaths = paths
    };

    private static List<string> Subfolders(string path)
    {
        try { return Directory.Exists(path) ? Directory.GetDirectories(path).ToList() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }

    private static string Combine(string root, params string[] parts) => Path.Combine(parts.Prepend(root).ToArray());
}
