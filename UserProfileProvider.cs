using System.Security.Principal;
using Microsoft.Win32;

namespace ThumbcacheViewer;

internal sealed record UserProfile(string ProfilePath, string DisplayName, bool IsCurrent)
{
    public string ExplorerPath => Path.Combine(
        IsCurrent ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                  : Path.Combine(ProfilePath, "AppData", "Local"),
        "Microsoft", "Windows", "Explorer");

    public override string ToString() => $"{DisplayName} ({ProfilePath})";
}

internal static class UserProfileProvider
{
    private const string ProfileListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";
    private static readonly HashSet<string> ExcludedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Public", "Default", "Default User", "All Users"
    };

    public static IReadOnlyList<UserProfile> GetProfiles()
    {
        string currentPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? currentSid = null;
        try { currentSid = WindowsIdentity.GetCurrent().User?.Value; }
        catch (Exception) { }

        List<UserProfile> profiles;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ProfileListKey)
                ?? throw new IOException("ProfileList is unavailable.");
            profiles = [];
            foreach (string sid in key.GetSubKeyNames())
            {
                if (!sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) &&
                    !sid.StartsWith("S-1-12-1-", StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    using var profileKey = key.OpenSubKey(sid);
                    string? rawPath = profileKey?.GetValue("ProfileImagePath") as string;
                    if (string.IsNullOrWhiteSpace(rawPath)) continue;
                    string path = Environment.ExpandEnvironmentVariables(rawPath);
                    if (!Directory.Exists(path)) continue;
                    bool isCurrent = string.Equals(sid, currentSid, StringComparison.OrdinalIgnoreCase) ||
                        PathsEqual(path, currentPath);
                    profiles.Add(new UserProfile(path, AccountName(sid, path), isCurrent));
                }
                catch (Exception)
                {
                    // An unreadable or malformed profile must not hide the other users.
                }
            }
        }
        catch (Exception)
        {
            profiles = FallbackProfiles(currentPath);
        }

        if (!profiles.Any(profile => profile.IsCurrent))
            profiles.Insert(0, new UserProfile(currentPath, CurrentAccountName(currentPath), true));

        return profiles
            .GroupBy(profile => profile.ProfilePath.TrimEnd(Path.DirectorySeparatorChar), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.FirstOrDefault(profile => profile.IsCurrent) ?? group.First())
            .OrderByDescending(profile => profile.IsCurrent)
            .ThenBy(profile => profile.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static List<UserProfile> FallbackProfiles(string currentPath)
    {
        var profiles = new List<UserProfile>();
        try
        {
            string systemDrive = Environment.GetEnvironmentVariable("SystemDrive")
                ?? Path.GetPathRoot(Environment.SystemDirectory)!;
            string usersDirectory = Path.Combine(systemDrive.TrimEnd(Path.DirectorySeparatorChar) +
                Path.DirectorySeparatorChar, "Users");
            foreach (string path in Directory.EnumerateDirectories(usersDirectory))
            {
                string name = Path.GetFileName(path);
                if (ExcludedFolders.Contains(name)) continue;
                profiles.Add(new UserProfile(path, name, PathsEqual(path, currentPath)));
            }
        }
        catch (Exception)
        {
            // The current profile is still added below.
        }
        return profiles;
    }

    private static string AccountName(string sid, string path)
    {
        try { return new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value; }
        catch (Exception)
        {
            return Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
        }
    }

    private static string CurrentAccountName(string path)
    {
        try
        {
            string? sid = WindowsIdentity.GetCurrent().User?.Value;
            if (sid is not null) return AccountName(sid, path);
        }
        catch (Exception) { }
        return Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(left), Path.TrimEndingDirectorySeparator(right),
            StringComparison.OrdinalIgnoreCase);
}
