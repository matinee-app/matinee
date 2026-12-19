using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Matinee.Core.Account;

namespace Matinee.App.Platform.Windows;

/// <summary>Access tokens, encrypted with DPAPI for the current Windows user: one file per sign-in under
/// <c>secrets\</c>. The pre-profiles <c>token.bin</c> is only copied from (<see cref="AdoptLegacyToken"/>). A file
/// that can't be read or decrypted (corrupt, copied from another user or machine) reads as signed out.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore(string dataDirectory) : ISecretStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Matinee.v1");

    private string LegacyPath => Path.Combine(dataDirectory, "token.bin");

    private string PathFor(string signInId)
    {
        if (!StorageIds.IsValid(signInId)) throw new ArgumentException("Not a sign-in id.", nameof(signInId));
        return Path.Combine(dataDirectory, "secrets", signInId + ".bin");
    }

    public string? ReadToken(string signInId) => Read(PathFor(signInId));

    public void WriteToken(string signInId, string token) => Write(PathFor(signInId), token);

    public void DeleteToken(string signInId) => Delete(PathFor(signInId));

    public bool AdoptLegacyToken(string signInId)
    {
        var target = PathFor(signInId);
        byte[] cipher;
        try
        {
            cipher = File.ReadAllBytes(LegacyPath);
        }
        // Only a missing file is "no token". Anything else (locked, access denied) throws, so the migration retries
        // instead of committing an account without its token.
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        WriteBytes(target, cipher);
        return true;
    }

    private static string? Read(string path)
    {
        try
        {
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            return plain.Length > 0 ? Encoding.UTF8.GetString(plain) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    private static void Write(string path, string token) =>
        WriteBytes(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser));

    private static void WriteBytes(string path, byte[] cipher)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, cipher);
        File.Move(tmp, path, overwrite: true);
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }
}
