using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace NovaSetlist.Services;

/// <summary>
/// The key Audio Buddy signs in to Nova One with (made by a portal admin in Nova One's Settings → Audio Buddy,
/// one per PC). Kept like the Google token: DPAPI-encrypted per Windows user in %APPDATA%\NovaSetlist, never in
/// appsettings.json next to the exe.
/// </summary>
public static class NovaOneKeyStore
{
    private static string KeyPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaSetlist", "novaone-key.bin");

    private static string? s_key;

    /// <summary>The key, or "" when none is set (or it was written by another Windows user).</summary>
    public static string Key => s_key ??= Load();

    private static string Load()
    {
        try
        {
            if (!File.Exists(KeyPath)) return "";
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain).Trim();
        }
        catch
        {
            return "";
        }
    }

    /// <summary>Saves the key (blank clears it). Returns false if it couldn't be written to disk;
    /// the key still works for this run.</summary>
    public static bool Save(string key)
    {
        key = key.Trim();
        s_key = key;
        try
        {
            if (key.Length == 0)
            {
                if (File.Exists(KeyPath)) File.Delete(KeyPath);
                return true;
            }
            var dir = Path.GetDirectoryName(KeyPath)!;
            Directory.CreateDirectory(dir);
            var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser);
            var tmp = KeyPath + ".tmp";
            File.WriteAllBytes(tmp, protectedBytes);
            File.Move(tmp, KeyPath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
