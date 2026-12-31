using System.Security.Cryptography;
using System.Text;

namespace Studio.Identity;

// The encrypted catalog also binds each sign-in to its full Dataverse target.
// The verified caller travels inside the protected payload, never through the renderer.
internal static class SavedSignIn
{
    private const int MaxCache = 2 * 1024 * 1024;
    private const byte Microsoft = 0;

    private static byte[] Binding(DesktopProfile profile) => SHA256.HashData(Encoding.UTF8.GetBytes(
        $"Studio.Desktop|saved|v1|{profile.StorageKey}|{profile.PublicClientId:D}"));

    internal static byte[] Protect(DesktopProfile profile, Guid user, byte[] value, CredentialKind? kind = null)
    {
        if (user == Guid.Empty || value.Length == 0 ||
            kind == null && (profile.PublicClientId == Guid.Empty || value.Length > MaxCache) ||
            kind != null && (profile.ApplicationId == Guid.Empty || value.Length > DesktopCredential.MaxBytes ||
                !Enum.IsDefined(kind.Value))) throw new InvalidDataException();
        var plain = new byte[17 + value.Length];
        try
        {
            plain[0] = kind.HasValue ? (byte)kind.Value : Microsoft;
            user.TryWriteBytes(plain.AsSpan(1, 16));
            value.CopyTo(plain, 17);
            return ProtectedData.Protect(plain, Binding(profile), DataProtectionScope.CurrentUser);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static (Guid User, byte Type, byte[] Data) Read(SavedTarget target, bool includeData = true)
    {
        var plain = ProtectedData.Unprotect(target.SignIn ?? throw new InvalidDataException(),
            Binding(target.Profile), DataProtectionScope.CurrentUser);
        try
        {
            if (plain.Length <= 17 || plain.Length > 17 + MaxCache) throw new InvalidDataException();
            var user = new Guid(plain.AsSpan(1, 16));
            var type = plain[0];
            if (user == Guid.Empty || (target.Profile.ApplicationId == Guid.Empty ? type != Microsoft :
                !Enum.IsDefined((CredentialKind)type) || plain.Length > 17 + DesktopCredential.MaxBytes))
                throw new InvalidDataException();
            return (user, type, includeData ? plain[17..] : []);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal static Guid MicrosoftCaller(SavedTarget target)
    {
        if (target.Profile.PublicClientId == Guid.Empty) throw new InvalidDataException();
        return Read(target, includeData: false).User;
    }

    internal static DesktopCredential Application(SavedTarget target)
    {
        if (target.Profile.ApplicationId == Guid.Empty) throw new InvalidDataException();
        var (user, type, data) = Read(target);
        return new((CredentialKind)type, data, user);
    }

    internal static byte[] Cache(SavedTarget target, out Guid user)
    {
        if (target.Profile.PublicClientId == Guid.Empty) throw new InvalidDataException();
        var result = Read(target);
        user = result.User;
        return result.Data;
    }
}
