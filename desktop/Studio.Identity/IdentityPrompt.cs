using System.Runtime.InteropServices;

namespace Studio.Identity;

internal static class IdentityPrompt
{
    private sealed class Owner(nint handle) : IWin32Window
    {
        public nint Handle { get; } = handle;
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint handle, out uint processId);

    internal static void RequireOwner(nint owner)
    {
        if (owner == 0 || GetWindowThreadProcessId(owner, out var process) == 0 || process != Environment.ProcessId)
            throw new InvalidOperationException("Open Studio in a desktop window to continue.");
    }

    // Each prompt has its own STA. Never share its message pump with another attempt.
    internal static Task<T> RunAsync<T>(nint owner, Func<IWin32Window, T> prompt, CancellationToken ct)
    {
        RequireOwner(owner);
        return RunOnStaAsync(() => prompt(new Owner(owner)), ct);
    }

    internal static Task<T> RunOnStaAsync<T>(Func<T> prompt, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled<T>(ct);
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                // A system picker can take time to close. Release the caller even if
                // that picker is blocked, and dispose any result that lost the race.
                using var registration = ct.Register(() => completion.TrySetCanceled(ct));
                ct.ThrowIfCancellationRequested();
                var result = prompt();
                if (ct.IsCancellationRequested) completion.TrySetCanceled(ct);
                if (!completion.TrySetResult(result) && result is IDisposable disposable) disposable.Dispose();
            }
            catch (OperationCanceledException) { completion.TrySetCanceled(); }
            catch (Exception ex) { completion.TrySetException(ex); }
        }) { IsBackground = true, Name = "Studio native sign-in" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    internal static bool ShowModal(Form dialog, IWin32Window owner, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        void Cancel()
        {
            try { dialog.BeginInvoke(() => dialog.DialogResult = DialogResult.Cancel); }
            catch (InvalidOperationException) { /* No handle yet, or the user already closed the dialog. */ }
        }
        dialog.Shown += (_, _) => { if (ct.IsCancellationRequested) Cancel(); };
        using var registration = ct.Register(Cancel);
        var result = dialog.ShowDialog(owner);
        ct.ThrowIfCancellationRequested();
        return result == DialogResult.OK;
    }

    private delegate bool WindowCallback(nint window, nint state);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint thread, WindowCallback callback, nint state);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    // OpenFileDialog and X509Certificate2UI expose no cancellation token. Their
    // modal loops pump this STA's timer. Only dismiss a direct child of the
    // verified owner on this attempt's private thread, never the active desktop window.
    internal static IDisposable WatchPicker(IWin32Window owner, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var handle = owner.Handle;
        RequireOwner(handle);
        var timer = new System.Windows.Forms.Timer { Interval = 100 };
        timer.Tick += (_, _) =>
        {
            if (!ct.IsCancellationRequested) return;
            const uint gwOwner = 4, wmClose = 0x0010;
            EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
            {
                if (GetWindow(window, gwOwner) != handle || !IsWindowVisible(window)) return true;
                timer.Stop();
                SendMessage(window, wmClose, 0, 0);
                return false;
            }, 0);
        };
        timer.Start();
        return timer;
    }

    internal static DesktopCredential Application(IWin32Window window, DesktopProfile profile, string method,
        bool remember, CredentialStore? store, CancellationToken ct, SavedTarget? entry = null)
    {
        ct.ThrowIfCancellationRequested();
        var target = $"Dataverse  ·  {profile.Origin.Host}\nApplication  {profile.ApplicationId:D}";
        var storage = remember ? "After verification, save this credential with Windows for this account. It will replace the previous saved credential."
            : "Use only for this connection. Existing saved credentials stay unchanged.";
        switch (method)
        {
            case "reconnect":
                Ask(window, ct, "Reconnect to Dataverse", target,
                    "Use the credential saved for this Windows account and verify the application again.", "Reconnect");
                ct.ThrowIfCancellationRequested();
                if (entry != null) return SavedSignIn.Application(entry);
                return (store ?? throw new InvalidOperationException("Save the environment before reconnecting.")).Read();
            case "secret":
                return DesktopCredential.Secret(Ask(window, ct, "Client secret", target, storage, "Verify", 4096));
            case "installed":
                Ask(window, ct, "Installed certificate", target, remember
                    ? "After verification, remember a reference to the certificate for this Windows account. The private key stays in the certificate store."
                    : "Choose a signing certificate in your Windows Personal store for this session.", "Choose");
                ct.ThrowIfCancellationRequested();
                return DesktopCredential.ChooseInstalled(window, ct);
            case "pfx":
                using (var picker = new OpenFileDialog
                {
                    Title = "Choose a password-protected Dataverse certificate",
                    Filter = "PKCS #12 certificate (*.pfx, *.p12)|*.pfx;*.p12",
                    RestoreDirectory = true,
                    AddToRecent = false
                })
                {
                    using (WatchPicker(window, ct))
                        if (picker.ShowDialog(window) != DialogResult.OK) throw new OperationCanceledException();
                    ct.ThrowIfCancellationRequested();
                    var password = Ask(window, ct, "Certificate password", target, remember
                        ? "After verification, protect and save a local copy of the private key for this Windows account. The password is discarded."
                        : "The private key will be used in memory. Studio will not retain the key or password.", "Verify", 1024);
                    ct.ThrowIfCancellationRequested();
                    return DesktopCredential.Pfx(picker.FileName, password);
                }
            default: throw new InvalidOperationException("Unknown sign-in option.");
        }
    }

    private static string Ask(IWin32Window owner, CancellationToken ct, string title, string target,
        string details, string action, int limit = 0)
    {
        using var font = new Font("Segoe UI", 10);
        using var form = new Form
        {
            Text = $"Dataverse Studio  ·  {title}", ShowIcon = false, ShowInTaskbar = false,
            Font = font, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false, MinimizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            AutoScaleMode = AutoScaleMode.Dpi, BackColor = Color.White, Padding = new Padding(18)
        };
        var layout = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill, AutoSize = true
        };
        form.Controls.Add(layout);
        layout.Controls.Add(new Label { Text = target, UseMnemonic = false, AutoSize = true, MaximumSize = new Size(440, 0) });
        layout.Controls.Add(new Label
        {
            Text = details, AutoSize = true, MaximumSize = new Size(440, 0), Margin = new Padding(3, 14, 3, 12),
            ForeColor = Color.FromArgb(55, 65, 81)
        });
        using var input = new TextBox
        {
            UseSystemPasswordChar = true, AccessibleName = title, Width = 440, MaxLength = limit,
            ImeMode = ImeMode.Disable, AutoCompleteMode = AutoCompleteMode.None
        };
        if (limit > 0) layout.Controls.Add(input);
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, Width = 440, Height = 48, Margin = new Padding(3, 14, 3, 0)
        };
        var ok = new Button { Text = action, AutoSize = true, DialogResult = DialogResult.OK, Enabled = limit == 0 };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([ok, cancel]);
        layout.Controls.Add(buttons);
        input.TextChanged += (_, _) => ok.Enabled = input.TextLength > 0;
        form.CancelButton = cancel;
        form.AcceptButton = ok;
        try
        {
            if (!ShowModal(form, owner, ct)) throw new OperationCanceledException();
            return input.Text;
        }
        finally
        {
            input.Clear();
            if (input.IsHandleCreated) input.ClearUndo();
        }
    }
}
