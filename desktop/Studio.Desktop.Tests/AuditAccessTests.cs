using System.Text.Json;
using Studio.Dataverse;
using Studio.Identity;
using Xunit;

namespace Studio.Desktop.Tests;

public class AuditAccessTests
{
    [Fact]
    public void Trace_denial_overrides_even_unmasked_and_prevents_trace_actions()
    {
        var uri = new Uri("https://sample.crm.dynamics.com");
        var environment = new DataverseEnvironment(Guid.NewGuid(), Guid.NewGuid(), null, "Test", uri, uri);
        var target = new VerifiedEnvironment(environment, Guid.NewGuid(), "unknown") { TraceAccess = false };
        using var workspace = new DesktopWorkspace(new LiveAccess(target, "unused", "alias", DateTimeOffset.UtcNow.AddMinutes(2), false), "Unmasked");
        Assert.Throws<DesktopError>(() => workspace.CheckAccess(workspace.Scope));
        var capabilities = JsonSerializer.SerializeToElement(workspace.Display()).GetProperty("capabilities");
        foreach (var key in new[] { "trace", "classify", "detail", "unmasked" })
            Assert.False(capabilities.GetProperty(key).GetBoolean());
    }
}
