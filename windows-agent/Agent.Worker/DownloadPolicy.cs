using Microsoft.Win32;

public static class DownloadPolicy
{
    private static readonly string[] PolicyKeys =
    [
        @"SOFTWARE\Policies\Google\Chrome",
        @"SOFTWARE\Policies\Microsoft\Edge",
        @"SOFTWARE\Policies\CocCoc",
        @"SOFTWARE\Policies\Coccoc",
        @"SOFTWARE\Policies\BraveSoftware\Brave"
    ];

    public static void AllowBrowserDownloads()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, view);
            foreach (var keyPath in PolicyKeys)
                ClearRestriction(machine, keyPath);
            foreach (var sid in users.GetSubKeyNames())
            {
                if (!sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) || sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var keyPath in PolicyKeys)
                    ClearRestriction(users, sid + "\\" + keyPath);
            }
        }
    }

    private static void ClearRestriction(RegistryKey root, string keyPath)
    {
        // Read-only check first: writing browser policy keys makes Chrome/Edge reload policies,
        // and this runs periodically, so only write when there is actually a value to remove.
        using (var current = root.OpenSubKey(keyPath, false))
        {
            if (current?.GetValue("DownloadRestrictions") == null) return;
        }
        using var key = root.OpenSubKey(keyPath, true);
        key?.DeleteValue("DownloadRestrictions", false);
    }
}
