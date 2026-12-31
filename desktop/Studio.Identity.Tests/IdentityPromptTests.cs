using System.Windows.Forms;
using Xunit;

namespace Studio.Identity.Tests;

public class IdentityPromptTests
{
    [Theory]
    [InlineData("secret")]
    [InlineData("reconnect")]
    [InlineData("installed")]
    [InlineData("pfx")]
    public void AlreadyCancelledAttemptsNeverReachTheCredentialOrPicker(string method)
    {
        var ct = new CancellationToken(true);
        var profile = new DesktopProfile(new("https://sample.crm.dynamics.com"), Guid.NewGuid(),
            Guid.NewGuid(), Guid.Empty, Guid.NewGuid());
        Assert.Throws<OperationCanceledException>(() =>
            IdentityPrompt.Application(null!, profile, method, false, null, ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelOrDeadlineReleasesAttemptEvenIfThePickerIsStillBlocked(bool deadline)
    {
        using var identity = DesktopIdentity.Offline(AppContext.BaseDirectory);
        using var cancel = new CancellationTokenSource();
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secret = DesktopCredential.Secret("test-marker");
        var pending = identity.RunAsync(token => IdentityPrompt.RunOnStaAsync(() =>
        {
            started.SetResult();
            release.Wait(TimeSpan.FromSeconds(15));
            return secret;
        }, token), cancel.Token, deadline ? TimeSpan.FromSeconds(1) : null);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (!deadline) cancel.Cancel();
            Assert.Same(pending, await Task.WhenAny(pending, Task.Delay(TimeSpan.FromSeconds(5))));
            if (deadline) await Assert.ThrowsAsync<TimeoutException>(() => pending);
            else await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.True(await identity.RunAsync(_ => Task.FromResult(true), default));
        }
        finally { release.Set(); }
        Assert.True(SpinWait.SpinUntil(() => secret.Value.All(b => b == 0), TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task CompletionTransfersCredentialOwnershipToCaller()
    {
        using var cancel = new CancellationTokenSource();
        using var result = await IdentityPrompt.RunOnStaAsync(() => DesktopCredential.Secret("marker"), cancel.Token);
        cancel.Cancel();
        Assert.Contains(result.Value, value => value != 0);
    }

    // Exercise the cancellation paths on our own STA using empty, invisible test forms.
    // Neither the Windows certificate store nor a credential prompt is used.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDismissesOnlyTheOwnedDialog(bool picker)
    {
        await IdentityPrompt.RunOnStaAsync(() =>
        {
            using var owner = new Form { ShowInTaskbar = false };
            using var dialog = new Form { ShowInTaskbar = false, Opacity = 0 };
            using var ct = new CancellationTokenSource();
            using var guard = new System.Windows.Forms.Timer { Interval = 3000 };
            guard.Tick += (_, _) => dialog.DialogResult = DialogResult.Abort;
            dialog.Shown += (_, _) => ct.CancelAfter(20);
            guard.Start();
            if (picker)
            {
                using var watch = IdentityPrompt.WatchPicker(owner, ct.Token);
                Assert.Equal(DialogResult.Cancel, dialog.ShowDialog(owner));
            }
            else
            {
                Assert.Throws<OperationCanceledException>(() =>
                    IdentityPrompt.ShowModal(dialog, owner, ct.Token));
                Assert.Equal(DialogResult.Cancel, dialog.DialogResult);
            }
            Assert.False(owner.IsDisposed);
            return true;
        }, default).WaitAsync(TimeSpan.FromSeconds(8));
    }
}
