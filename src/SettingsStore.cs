using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SshTunnel;

/// <summary>Saves the profile; secrets are encrypted with DPAPI (current Windows user).</summary>
static class SettingsStore
{
    static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SshTunnel");
    static readonly string FilePath = Path.Combine(Dir, "settings.json");

    public static Profile Load()
    {
        if (!File.Exists(FilePath)) return new Profile();
        var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(FilePath)) ?? new Profile();
        p.Password = Unprotect(p.Password);
        p.PrivateKey = Unprotect(p.PrivateKey);
        p.Passphrase = Unprotect(p.Passphrase);
        p.Jump.Password = Unprotect(p.Jump.Password);
        p.Jump.PrivateKey = Unprotect(p.Jump.PrivateKey);
        p.Jump.Passphrase = Unprotect(p.Jump.Passphrase);
        return p;
    }

    public static void Save(Profile p)
    {
        var copy = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(p))!;
        copy.Password = Protect(p.Password);
        copy.PrivateKey = Protect(p.PrivateKey);
        copy.Passphrase = Protect(p.Passphrase);
        copy.Jump.Password = Protect(p.Jump.Password);
        copy.Jump.PrivateKey = Protect(p.Jump.PrivateKey);
        copy.Jump.Passphrase = Protect(p.Jump.Passphrase);
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, FilePath, overwrite: true);
    }

    static string Protect(string s) => s.Length == 0 ? "" : Convert.ToBase64String(
        ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));

    static string Unprotect(string s) => s.Length == 0 ? "" : Encoding.UTF8.GetString(
        ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser));
}
