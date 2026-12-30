using System.Security.Cryptography;

namespace Studio.Web;

// Request-only input. Never return this type, put it on a card or log the request.
internal sealed record ApplicationCredential(string Kind, string? Secret = null, byte[]? Pfx = null,
    string? Password = null, string? Reference = null)
{
    public void ClearBytes()
    {
        if (Pfx != null) CryptographicOperations.ZeroMemory(Pfx);
    }

    public override string ToString() => "[application credential]";
}

internal interface IApplicationTokens
{
    IDelegation Create(Identity owner, Guid tenantId, Guid clientId, Uri origin,
        ApplicationCredential credential, bool shared);
}
