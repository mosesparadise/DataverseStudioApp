using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Studio.Identity;

internal enum CredentialKind : byte { Secret = 1, Installed = 2, Pfx = 3 }

internal sealed class DesktopCredential(CredentialKind kind, byte[] value, Guid? expectedUser = null) : IDisposable
{
    internal const int MaxBytes = 256 * 1024;
    internal CredentialKind Kind { get; } = kind;
    internal byte[] Value { get; } = value;
    internal Guid? ExpectedUser { get; } = expectedUser;
    public void Dispose() => CryptographicOperations.ZeroMemory(Value);

    internal static DesktopCredential Secret(string secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || secret.Length > 4096 || secret.Any(char.IsControl))
            throw new InvalidOperationException("Enter a valid client secret.");
        return new(CredentialKind.Secret, Encoding.UTF8.GetBytes(secret));
    }

    internal static DesktopCredential Pfx(string path, string password)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (source.Length is <= 0 or > MaxBytes || password.Length is 0 or > 1024)
            throw new InvalidOperationException("Choose a password-protected PFX of up to 256 KB.");
        var bytes = new byte[source.Length];
        try
        {
            source.ReadExactly(bytes);
            using var certificate = LoadPfx(bytes, password, exportable: true);
            // Drop the original password. The normalized bytes only exist in memory or under DPAPI.
            return new(CredentialKind.Pfx, certificate.Export(X509ContentType.Pkcs12, string.Empty));
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static DesktopCredential ChooseInstalled(IWin32Window owner, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var all = store.Certificates;
        try
        {
            var candidates = new X509Certificate2Collection();
            foreach (var certificate in all)
                if (Usable(certificate)) candidates.Add(certificate);
            if (candidates.Count == 0)
                throw new InvalidOperationException("No current RSA signing certificate is available in your Personal store.");
            X509Certificate2Collection selected;
            using (IdentityPrompt.WatchPicker(owner, ct))
                selected = X509Certificate2UI.SelectFromCollection(candidates, "Dataverse",
                    "Select the application's signing certificate.", X509SelectionFlag.SingleSelection, owner.Handle);
            try
            {
                ct.ThrowIfCancellationRequested();
                if (selected.Count != 1) throw new OperationCanceledException();
                return new(CredentialKind.Installed, selected[0].GetCertHash(HashAlgorithmName.SHA256));
            }
            finally { foreach (var certificate in selected) certificate.Dispose(); }
        }
        finally { foreach (var certificate in all) certificate.Dispose(); }
    }

    internal X509Certificate2 Certificate()
    {
        if (Kind == CredentialKind.Pfx) return LoadPfx(Value, string.Empty, exportable: false);
        if (Kind != CredentialKind.Installed) throw new InvalidDataException();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var all = store.Certificates;
        try
        {
            var matches = all.Where(c => c.GetCertHash(HashAlgorithmName.SHA256).AsSpan().SequenceEqual(Value)).ToList();
            if (matches.Count != 1 || !Usable(matches[0]))
                throw new InvalidOperationException("The selected signing certificate is unavailable or expired.");
            return new X509Certificate2(matches[0]);
        }
        finally { foreach (var certificate in all) certificate.Dispose(); }
    }

    private static X509Certificate2 LoadPfx(byte[] bytes, string password, bool exportable)
    {
        var flags = X509KeyStorageFlags.EphemeralKeySet;
        if (exportable) flags |= X509KeyStorageFlags.Exportable;
        var certificate = X509CertificateLoader.LoadPkcs12(bytes, password, flags, new Pkcs12LoaderLimits
        {
            MaxCertificates = 8, MaxKeys = 1, IndividualKdfIterationLimit = 500_000,
            MacIterationLimit = 500_000, TotalKdfIterationLimit = 1_000_000
        });
        try
        {
            if (!Usable(certificate)) throw new CryptographicException();
            return certificate;
        }
        catch { certificate.Dispose(); throw; }
    }

    private static bool Usable(X509Certificate2 certificate)
    {
        if (!certificate.HasPrivateKey || certificate.NotBefore > DateTime.Now || certificate.NotAfter <= DateTime.Now ||
            certificate.Extensions.OfType<X509KeyUsageExtension>()
                .Any(usage => !usage.KeyUsages.HasFlag(X509KeyUsageFlags.DigitalSignature))) return false;
        try
        {
            using var rsa = certificate.GetRSAPublicKey();
            return rsa is { KeySize: >= 2048 };
        }
        catch (CryptographicException) { return false; }
    }
}
