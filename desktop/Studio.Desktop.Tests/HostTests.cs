using System.Collections.Concurrent;
using System.Text.Json;
using Xunit;

namespace Studio.Desktop.Tests;

public sealed class HostTests
{
    [Theory]
    [InlineData("WPF")]
    [InlineData("Avalonia")]
    [InlineData("Electron")]
    public void OnlyExplicitLocalDebugSessionsUseTheTrialFolder(string candidate)
    {
        const string root = "test-root";
        var interactive = Path.Combine(root, "DataverseStudio.Desktop", candidate, "interactive");
        var smoke = Path.Combine(root, "DataverseStudio.Desktop", candidate, "smoke");
        foreach (var option in new string?[] { null, "", "0", "true", "1 " })
        {
            Assert.False(DesktopHost.LocalTestEnabled(option));
            Assert.Equal(interactive, DesktopHost.DataFolder(root, candidate, false, option));
            Assert.Equal(smoke, DesktopHost.DataFolder(root, candidate, true, option));
        }
        Assert.Equal(smoke, DesktopHost.DataFolder(root, candidate, true, "1"));
#if DEBUG
        Assert.True(DesktopHost.LocalTestEnabled("1"));
        Assert.Equal(Path.Combine(root, "DataverseStudio.Trial", candidate, "interactive"),
            DesktopHost.DataFolder(root, candidate, false, "1"));
#else
        Assert.False(DesktopHost.LocalTestEnabled("1"));
        Assert.Equal(interactive, DesktopHost.DataFolder(root, candidate, false, "1"));
#endif
    }

    [Fact]
    public void LocalTestActivationCannotBringUpTheRegularDesktopSession()
    {
        var channel = Guid.NewGuid();
        using var normal = new Activation("WPF", [], "", channel);
        using var trial = new Activation("WPF", [], "", channel, localTest: true);
        using var smoke = new Activation("WPF", [], "smoke", channel);
        Assert.True(normal.Primary);
        Assert.True(trial.Primary);
        Assert.True(smoke.Primary);
    }

    [Theory]
    [InlineData("WPF", "dsv-wpf", "trace")]
    [InlineData("Electron", "dsv-electron", "trace")]
    [InlineData("Avalonia", "dsv-avalonia", "trace")]
    public async Task InitialLaunchAndSecondInstanceDeliverOnlyOneReviewEach(string name, string scheme, string kind)
    {
        var test = Guid.NewGuid();
        string Link() => $"{scheme}://{kind}/{new string('a', 64)}/live/{Guid.NewGuid():D}";
        var cold = Link();
        var warm = Link();
        var received = new ConcurrentQueue<string?>();
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var primary = new Activation(name, [cold], "", test);
        var loop = primary.ListenAsync(link =>
        {
            received.Enqueue(link);
            delivered.TrySetResult();
        });
        try
        {
            Assert.True(primary.Primary);
            Assert.Equal(cold, primary.Initial);
            using var second = new Activation(name, [warm], "", test);
            Assert.False(second.Primary);
            await delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            primary.Dispose();
            await loop.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal(warm, Assert.Single(received));
    }

    [Theory]
    [InlineData("dsv-avalonia://trace/1")]
    [InlineData("dsv-wpf://trace/1?token=anything")]
    [InlineData("https://example.com")]
    [InlineData("dsv-wpf://trace/1 --smoke")]
    public void InvalidLaunchNeverOpensAnUnrelatedTarget(string arg)
    {
        using var launch = new Activation("WPF", [arg], "", Guid.NewGuid());
        Assert.Null(launch.Initial);
    }

    [Fact]
    public void BridgeIgnoresOtherDocumentsOversizeAndInvalidRequests()
    {
        using var host = new DesktopHost("HostTest-" + Guid.NewGuid().ToString("N"), ["--smoke"]);
        var messages = new List<string>();
        host.Send += messages.Add;
        const string session = """{"id":7,"action":"session","body":{}}""";
        host.Receive("https://studio.local/", session);
        host.Receive(DesktopHost.Document + "?other", session);
        host.Receive("https://studio.local.example/index.html", session);
        host.Receive(DesktopHost.Document, session.PadRight(20481));
        host.Receive(DesktopHost.Document, "not JSON");
        Assert.Empty(messages);
        host.Receive(DesktopHost.Document, session);
        using var reply = JsonDocument.Parse(Assert.Single(messages));
        Assert.Equal(7, reply.RootElement.GetProperty("id").GetInt32());
        Assert.False(reply.RootElement.GetProperty("result").GetProperty("liveConfigured").GetBoolean());
        messages.Clear();
        host.Receive(DesktopHost.Document, """{"id":8,"action":"missing","body":{"marker":"private-input"}}""");
        var error = Assert.Single(messages);
        Assert.Contains("Unknown desktop operation", error);
        Assert.DoesNotContain("private-input", error);
    }
}
