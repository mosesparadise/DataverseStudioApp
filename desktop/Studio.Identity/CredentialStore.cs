using System.Security.Cryptography;
using System.Text;

namespace Studio.Identity;

// One protected entry per Windows user, verified tenant/organization/origin and application.
// Credentials are separate from UI settings.
internal sealed class CredentialStore
{
    private const int MaxFileSize = 512 * 1024;
    private readonly byte[] binding;
    internal string FilePath { get; }
    internal bool Exists => File.Exists(FilePath);

    // One self-service environment per host. A deterministic slot allows recovery
    // even when the associated public settings have been damaged or removed.
    internal static string EnvironmentSlot(string directory) =>
        Path.Combine(Path.GetFullPath(directory), "identity", "environment.bin");

    internal CredentialStore(string directory, string profile, bool selfService = false)
    {
        if (selfService) profile = "environment|" + profile;
        binding = SHA256.HashData(Encoding.UTF8.GetBytes($"Studio.Identity|v1|{profile}"));
        FilePath = selfService ? EnvironmentSlot(directory) :
            Path.Combine(Path.GetFullPath(directory), "identity", $"{Convert.ToHexString(binding)}.bin");
    }

    internal void Forget()
    {
        try { File.Delete(FilePath); }
        catch (DirectoryNotFoundException) { }
    }

    internal void Save(DesktopCredential credential, Guid userId)
    {
        if (userId == Guid.Empty || credential.Value.Length is 0 or > DesktopCredential.MaxBytes)
            throw new InvalidDataException();

        // Fixed header followed by secret bytes, a normalized PKCS#12, or just a local key reference.
        var plain = new byte[17 + credential.Value.Length];
        plain[0] = (byte)credential.Kind;
        userId.TryWriteBytes(plain.AsSpan(1, 16));
        credential.Value.CopyTo(plain, 17);
        byte[] ciphertext;
        try { ciphertext = ProtectedData.Protect(plain, binding, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(plain); }

        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var stage = FilePath + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(ciphertext);
                stream.Flush(flushToDisk: true);
            }
            File.Move(stage, FilePath, overwrite: true);
        }
        finally { File.Delete(stage); }
    }

    internal DesktopCredential Read()
    {
        using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > MaxFileSize) throw new InvalidDataException();
        var encrypted = new byte[stream.Length];
        stream.ReadExactly(encrypted);
        var plain = ProtectedData.Unprotect(encrypted, binding, DataProtectionScope.CurrentUser);
        try
        {
            if (plain.Length is <= 17 or > 17 + DesktopCredential.MaxBytes) throw new InvalidDataException();
            var userId = new Guid(plain.AsSpan(1, 16));
            if (userId == Guid.Empty || !Enum.IsDefined((CredentialKind)plain[0])) throw new InvalidDataException();
            return new((CredentialKind)plain[0], plain[17..], userId);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}
