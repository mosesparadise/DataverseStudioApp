using Xunit;

namespace Studio.Dataverse.Tests;

public class TraceMaskTests
{
    [Theory]
    [InlineData("Authorization: Bearer top.secret")]
    [InlineData("Bearer top.secret")]
    [InlineData("Basic top.secret")]
    [InlineData("CLIENT_SECRET = 'top.secret'")]
    [InlineData("{\"access_token\":\"top.secret\"}")]
    [InlineData("Url=https://nimbus.invalid;User Id=svc;Password=top.secret;")]
    [InlineData("https://example.invalid/?sv=aa&sig=top.secret&sp=x")]
    [InlineData("API-Key: top.secret")]
    [InlineData("fullName: top.secret")]
    [InlineData("top.secret@contoso.example")]
    [InlineData("top.\u200bsecret@contoso.example")]
    public void HidesCommonSecretsAndContacts(string content)
    {
        var result = TraceMask.Mask("Before\n" + content + "\nAfter");
        Assert.DoesNotContain("top.", result);
        Assert.Contains("[redacted]", result);
        Assert.StartsWith("Before\n", result);
        Assert.EndsWith("\nAfter", result);
    }

    [Fact]
    public void StripsControlsAndMasksSensitiveIdentifiersWhilePreservingUsefulText()
    {
        var result = TraceMask.Mask("ValidateAddress\tHTTP 422\u0000\u001b\u202e\n"
            + "+1 (206) 555-0101\n"
            + "eyJaaaaaa.bbbbbbb.cccccc\n"
            + "a432f782-b514-4be8-a9cc-2218e96a2ee7\n"
            + "a432f782b5144be8a9cc2218e96a2ee7\n"
            + "at Contoso.Crm.ValidateAddress.Execute()\r\nElapsed 614 ms");
        Assert.Equal("ValidateAddress\tHTTP 422\n[redacted]\n[redacted]\n[redacted]\n[redacted]\n"
            + "at Contoso.Crm.ValidateAddress.Execute()\r\nElapsed 614 ms", result);
    }

    [Fact]
    public void FailsClosedForExcessiveInput()
    {
        Assert.Equal("[redacted]", TraceMask.Mask(new string('x', 128 * 1024 + 1)));
    }
}
