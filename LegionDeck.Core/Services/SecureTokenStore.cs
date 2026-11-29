using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace LegionDeck.Core.Services;

/// <summary>
/// Drop-in replacement for File.ReadAllText / File.WriteAllText for anything under
/// %LOCALAPPDATA%\LegionDeck\AuthTokens. Contents are encrypted with Windows DPAPI
/// (CurrentUser scope), so tokens and cookies are unreadable to other Windows users
/// and useless if the file is copied to another machine.
///
/// Migration: files written by older builds are plaintext. They are read as-is and
/// re-written encrypted on first read, so nobody has to sign in again after upgrading.
/// File names are unchanged, so File.Exists checks and FileSystemWatchers keep working.
/// </summary>
public static class SecureTokenStore
{
    private const string Header = "LDENC1:";
    // Ties the ciphertext to this app; not a secret.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LegionDeck.AuthTokens.v1");

    public static string AuthTokensFolder
    {
        get
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "AuthTokens");
            Directory.CreateDirectory(path);
            return path;
        }
    }

    public static string Protect(string plaintext)
    {
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plaintext ?? string.Empty), Entropy, DataProtectionScope.CurrentUser);
        return Header + Convert.ToBase64String(data);
    }

    /// <summary>Returns the plaintext and whether the stored value was legacy plaintext.</summary>
    public static (string Text, bool WasLegacy) Unprotect(string stored)
    {
        if (stored == null) return (string.Empty, false);
        if (!stored.StartsWith(Header, StringComparison.Ordinal)) return (stored, true);
        var data = ProtectedData.Unprotect(Convert.FromBase64String(stored.Substring(Header.Length)), Entropy, DataProtectionScope.CurrentUser);
        return (Encoding.UTF8.GetString(data), false);
    }

    public static void WriteAllText(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Protect(contents));
    }

    public static async Task WriteAllTextAsync(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, Protect(contents));
    }

    public static string ReadAllText(string path)
    {
        var (text, legacy) = Unprotect(File.ReadAllText(path));
        if (legacy) TryMigrate(path, text);
        return text;
    }

    public static async Task<string> ReadAllTextAsync(string path)
    {
        var (text, legacy) = Unprotect(await File.ReadAllTextAsync(path));
        if (legacy) TryMigrate(path, text);
        return text;
    }

    /// <summary>
    /// Encrypts any plaintext files left in AuthTokens (e.g. Xbox/Ubisoft files that are only
    /// read occasionally), so nothing sits unencrypted until its store happens to refresh.
    /// Returns the number of files encrypted. Safe to call every start-up.
    /// </summary>
    public static int MigrateAll()
    {
        int count = 0;
        try
        {
            if (!Directory.Exists(AuthTokensFolder)) return 0;
            foreach (var file in Directory.GetFiles(AuthTokensFolder))
            {
                try
                {
                    var stored = File.ReadAllText(file);
                    var (text, legacy) = Unprotect(stored);
                    if (legacy && stored.Length > 0) { TryMigrate(file, text); count++; }
                }
                catch { /* skip unreadable or locked files */ }
            }
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
        return count;
    }

    private static void TryMigrate(string path, string plaintext)
    {
        try { File.WriteAllText(path, Protect(plaintext)); }
        catch (Exception ex)
        {
            try
            {
                var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
                File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [SecureTokenStore] Could not encrypt legacy file {Path.GetFileName(path)}: {ex.Message}\n");
            }
            catch { /* logging must never break auth */ }
        }
    }
}
