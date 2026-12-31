using Studio.Dataverse;
using Xunit;

namespace Studio.Identity.Tests;

public class DiscoveryPromptTests
{
    private static readonly Guid Tenant = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly DataverseEnvironment Dev = new(Tenant, Guid.Parse("20000000-0000-0000-0000-000000000002"),
        null, "Development", new("https://dev.crm.dynamics.com"), new("https://dev.api.crm.dynamics.com"));

    [Fact]
    public void SearchFiltersByTenantAndReturnsTheOriginalRowDespiteDuplicateNames()
    {
        var second = Dev with
        {
            OrganizationId = Guid.NewGuid(), ResourceOrigin = new("https://qa.crm.dynamics.com"),
            ApiOrigin = new("https://qa.api.crm.dynamics.com")
        };
        DataverseEnvironment[] rows =
            [Dev, second, Dev with { TenantId = Guid.NewGuid() }, Dev with { OrganizationId = Guid.Empty }];
        Assert.Equal([Dev, second], DiscoveryPrompt.Search(rows, Tenant, " deVelop "));
        Assert.Same(second, Assert.Single(DiscoveryPrompt.Search(rows, Tenant, "QA.CRM")));
        Assert.Same(Dev, Assert.Single(DiscoveryPrompt.Search(rows, Tenant, Dev.OrganizationId.ToString("D"))));
        Assert.Empty(DiscoveryPrompt.Search(rows, Tenant, "not present"));
        Assert.Empty(DiscoveryPrompt.Search(rows, Guid.Empty, ""));
        Assert.Empty(DiscoveryPrompt.Search([], Tenant, ""));
    }

    [Theory]
    [InlineData("QA\r\nTenant")]
    [InlineData("QA\u2028Tenant")]
    [InlineData("QA\u2029Tenant")]
    [InlineData("QA\u202EMOC")]
    [InlineData("QA\U000E0020Tenant")]
    [InlineData("ClientSecret=private-marker")]
    [InlineData("Tenant;private-marker")]
    public void UnsafeRemoteLabelsUseTheHostAndUnsafeUserLabelsAreRejected(string unsafeName)
    {
        var row = Dev with { Name = unsafeName };
        Assert.Equal(row.ResourceOrigin.Host, DiscoveryPrompt.Name(row));
        Assert.Equal(row.ResourceOrigin.Host, DiscoveryPrompt.Select(row, "", "Metadata", true, false).DisplayName);
        var error = Assert.Throws<InvalidOperationException>(() =>
            DiscoveryPrompt.Select(row, unsafeName, "Metadata", true, false));
        Assert.DoesNotContain(unsafeName, error.Message);
    }

    [Fact]
    public void DiscoveredLabelsRespectCatalogSizeLimits()
    {
        var label = new string('a', 63);
        var row = Dev with { Name = new string('b', 81), ResourceOrigin = new($"https://{label}.crm21.dynamics.com") };
        Assert.Equal(label, DiscoveryPrompt.Name(row));
        Assert.Throws<InvalidOperationException>(() => DiscoveryPrompt.Select(row, row.Name, "Detail", true, false));
        Assert.Throws<InvalidOperationException>(() => DiscoveryPrompt.Select(row, "", "Raw", true, false));
    }

    [Theory]
    [InlineData("Metadata", false, false, false)]
    [InlineData("Metadata", false, true, false)]
    [InlineData("Classify", true, false, false)]
    [InlineData("Detail", true, true, true)]
    [InlineData("Unmasked", false, true, false)]
    [InlineData("Unmasked", true, true, true)]
    public void RememberingSignInRequiresBothExplicitChoices(string access, bool remember, bool signIn, bool expected)
    {
        var result = DiscoveryPrompt.Select(Dev, "  My environment  ", access, remember, signIn);
        Assert.Same(Dev, result.Environment);
        Assert.Null(result.AnotherTenant);
        Assert.Equal("My environment", result.DisplayName);
        Assert.Equal(access, result.AccessLevel);
        Assert.Equal(remember, result.RememberEnvironment);
        Assert.Equal(expected, result.RememberSignIn);
        Assert.DoesNotContain(Dev.ResourceOrigin.Host, result.ToString());
        Assert.DoesNotContain("My environment", result.ToString());
    }

    [Fact]
    public void AllNativePickersDefaultToMetadataAndRestoreTheCurrentSessionChoice()
    {
        var captions = NativeTraceAccess.Captions;
        Assert.Equal("Metadata", NativeTraceAccess.Level(0));
        Assert.Equal("Metadata", NativeTraceAccess.Level(-1));
        Assert.Equal("Metadata", NativeTraceAccess.Level(captions.Length));
        Assert.Equal(-1, NativeTraceAccess.Index("unmasked"));
        Assert.Equal("Unmasked trace messages and exception details (this session only)",
            captions[NativeTraceAccess.Index("Unmasked")]);
        foreach (var level in new[] { "Metadata", "Classify", "Detail", "Unmasked" })
            Assert.Equal(level, NativeTraceAccess.Level(NativeTraceAccess.Index(level)));
    }

    [Fact]
    public void CancellationOrUnknownAccessCannotApproveUnmaskedViewing()
    {
        var origin = Dev.ResourceOrigin;
        Assert.False(DiscoveryPrompt.ConfirmAccess(null!, "Unmasked", origin, true, new CancellationToken(true)));
        Assert.False(DiscoveryPrompt.ConfirmAccess(null!, "Raw", origin, true, default));
        Assert.False(DiscoveryPrompt.ConfirmAccess(null!, "unmasked", origin, false, default));
        Assert.True(DiscoveryPrompt.ConfirmAccess(null!, "Detail", origin, true, default));
    }

    [Fact]
    public void CanceledDiscoveryNeverCreatesAPrompt()
    {
        var ct = new CancellationToken(true);
        var profile = new DesktopProfile(Dev.ResourceOrigin, Tenant, Dev.OrganizationId, Guid.NewGuid(), Guid.Empty);
        Assert.Throws<OperationCanceledException>(() => DiscoveryPrompt.Client(null!, ct));
        Assert.Throws<OperationCanceledException>(() =>
            DiscoveryPrompt.Choose(null!, [Dev], "Test", Tenant, profile.PublicClientId, ct));
        Assert.Throws<OperationCanceledException>(() => DiscoveryPrompt.ChangeAccess(null!, profile, ct));
    }
}
