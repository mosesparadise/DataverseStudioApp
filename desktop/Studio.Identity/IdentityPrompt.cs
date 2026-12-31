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

    // Both hosts may call us on a worker. Keep all native dialogs on one owned STA.
    internal static Task<T> RunAsync<T>(nint owner, Func<IWin32Window, T> prompt, CancellationToken ct)
    {
        RequireOwner(owner);
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                var result = prompt(new Owner(owner));
                if (ct.IsCancellationRequested)
                {
                    if (result is IDisposable disposable) disposable.Dispose();
                    completion.TrySetCanceled(ct);
                }
                else completion.TrySetResult(result);
            }
            catch (OperationCanceledException) { completion.TrySetCanceled(); }
            catch (Exception ex) { completion.TrySetException(ex); }
        }) { IsBackground = true, Name = "Studio native sign-in" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    internal static DesktopCredential Application(IWin32Window window, DesktopProfile profile, string method,
        bool remember, CredentialStore? store, CancellationToken ct, SavedTarget? entry = null)
    {
        var target = $"Dataverse  ·  {profile.Origin.Host}\nApplication  {profile.ApplicationId:D}";
        var storage = remember ? "After verification, save this credential with Windows for this account. It will replace the previous saved credential."
            : "Use only for this connection. Existing saved credentials stay unchanged.";
        switch (method)
        {
            case "reconnect":
                Ask(window, "Reconnect to Dataverse", target,
                    "Use the credential saved for this Windows account and verify the application again.", "Reconnect");
                ct.ThrowIfCancellationRequested();
                if (entry != null) return SavedSignIn.Application(entry);
                return (store ?? throw new InvalidOperationException("Save the environment before reconnecting.")).Read();
            case "secret":
                return DesktopCredential.Secret(Ask(window, "Client secret", target, storage, "Verify", 4096));
            case "installed":
                Ask(window, "Installed certificate", target, remember
                    ? "After verification, remember a reference to the certificate for this Windows account. The private key stays in the certificate store."
                    : "Choose a signing certificate in your Windows Personal store for this session.", "Choose");
                ct.ThrowIfCancellationRequested();
                return DesktopCredential.ChooseInstalled(window.Handle);
            case "pfx":
                using (var picker = new OpenFileDialog
                {
                    Title = "Choose a password-protected Dataverse certificate",
                    Filter = "PKCS #12 certificate (*.pfx, *.p12)|*.pfx;*.p12",
                    RestoreDirectory = true,
                    AddToRecent = false
                })
                {
                    if (picker.ShowDialog(window) != DialogResult.OK) throw new OperationCanceledException();
                    ct.ThrowIfCancellationRequested();
                    var password = Ask(window, "Certificate password", target, remember
                        ? "After verification, protect and save a local copy of the private key for this Windows account. The password is discarded."
                        : "The private key will be used in memory. Studio will not retain the key or password.", "Verify", 1024);
                    ct.ThrowIfCancellationRequested();
                    return DesktopCredential.Pfx(picker.FileName, password);
                }
            default: throw new InvalidOperationException("Unknown sign-in option.");
        }
    }

    private static string Ask(IWin32Window owner, string title, string target, string details, string action, int limit = 0)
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
        if (form.ShowDialog(owner) != DialogResult.OK) throw new OperationCanceledException();
        return input.Text;
    }
}
