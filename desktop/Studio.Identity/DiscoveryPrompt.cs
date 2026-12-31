using System.Globalization;
using System.Text;
using Studio.Dataverse;

namespace Studio.Identity;

internal sealed record DiscoverySelection(DataverseEnvironment? Environment, Guid? AnotherTenant,
    string? DisplayName, string AccessLevel, bool RememberEnvironment, bool RememberSignIn)
{
    public override string ToString() => "Native environment selection";
}

// Discovery results and account information stay on the host's owned STA dialog.
internal static class DiscoveryPrompt
{
    private const int Width = 600;
    private static readonly Color Muted = Color.FromArgb(67, 86, 106);
    private static readonly Color Accent = Color.FromArgb(0, 100, 93);

    internal static Guid Client(IWin32Window owner, CancellationToken ct) =>
        RequestId(owner, ct, "Desktop client ID", "Use the application (client) ID of the Microsoft Entra " +
            "public desktop app approved for Studio. Ask your administrator for this ID if needed. Never enter a secret.",
            "Sign in") ?? throw new OperationCanceledException();

    private static Guid? RequestId(IWin32Window owner, CancellationToken ct, string title, string instructions,
        string action, Guid? current = null)
    {
        ct.ThrowIfCancellationRequested();
        using var dialog = new Window(title, action, 268);
        var input = new TextBox
        {
            Width = Width, AccessibleName = title, MaxLength = 64,
            PlaceholderText = "00000000-0000-0000-0000-000000000000"
        };
        var hint = Caption("", Color.FromArgb(161, 32, 37));
        hint.AccessibleRole = AccessibleRole.Alert;
        dialog.Body.Controls.AddRange([Caption(instructions), input, hint]);
        Guid? accepted = null;
        dialog.Confirm.Click += (_, _) =>
        {
            if (!Guid.TryParseExact(input.Text.Trim(), "D", out var id) || id == Guid.Empty || id == current)
            {
                hint.Text = current == null ? "Enter a valid desktop client ID." : "Enter a different, valid tenant ID.";
                input.Focus();
                input.SelectAll();
                return;
            }
            accepted = id;
            dialog.DialogResult = DialogResult.OK;
        };
        dialog.AcceptButton = dialog.Confirm;
        return dialog.Open(owner, ct) ? accepted : null;
    }

    // Don't let untrusted names impersonate another row or supply a connection setting.
    private static bool Plain(string text, int max = 80) => text.Length > 0 && text.Length <= max &&
        !text.EnumerateRunes().Any(c => c.Value is ';' or '=' || Rune.GetUnicodeCategory(c) is
            UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    internal static string Name(DataverseEnvironment item)
    {
        if (Plain(item.Name) && !string.IsNullOrWhiteSpace(item.Name)) return item.Name.Trim();
        var host = item.ResourceOrigin.Host;
        return host.Length <= 80 ? host : host.Split('.')[0];
    }

    internal static IEnumerable<DataverseEnvironment> Search(IReadOnlyList<DataverseEnvironment> items,
        Guid tenant, string query)
    {
        var term = query.Trim();
        return items.Where(item => tenant != Guid.Empty && item.TenantId == tenant && item.OrganizationId != Guid.Empty &&
            (Name(item).Contains(term, StringComparison.OrdinalIgnoreCase) ||
             item.ResourceOrigin.Host.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             item.OrganizationId.ToString("D").Contains(term, StringComparison.OrdinalIgnoreCase)));
    }

    internal static DiscoverySelection Select(DataverseEnvironment item, string label, string access,
        bool remember, bool signIn)
    {
        var name = string.IsNullOrWhiteSpace(label) ? Name(item) : label.Trim(' ');
        if (!Plain(name)) throw new InvalidOperationException("Enter a short, plain environment name.");
        if (NativeTraceAccess.Index(access) < 0)
            throw new InvalidOperationException("Choose a trace access level.");
        return new(item, null, name.Trim(), access, remember, remember && signIn);
    }

    internal static DiscoverySelection Choose(IWin32Window owner, IReadOnlyList<DataverseEnvironment> environments,
        string account, Guid tenant, Guid clientId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var dialog = new Window("Choose an environment", "Connect", 716);
        dialog.Body.Controls.AddRange([
            Caption(Plain(account, 320) ? $"Signed in as {account}" : "Signed in with Microsoft", Accent),
            Caption($"Tenant  {tenant:D}\nClient ID  {clientId:D}")
        ]);
        var another = new Button { Text = "Another tenant…", Width = 155, Height = 36 };
        dialog.Actions.Controls.Add(another);
        DiscoverySelection? answer = null;
        another.Click += (_, _) =>
        {
            try
            {
                if (RequestId(dialog, ct, "Another tenant",
                    "Enter the Microsoft Entra tenant ID of an organization where you have access. " +
                    "Microsoft may ask you to sign in again.", "Find environments", tenant) is not Guid id) return;
                answer = new(null, id, null, "Metadata", false, false);
                dialog.DialogResult = DialogResult.OK;
            }
            catch (OperationCanceledException) { dialog.DialogResult = DialogResult.Cancel; }
        };

        var search = new TextBox
        {
            Width = Width, AccessibleName = "Search environments", MaxLength = 128,
            PlaceholderText = "Search by name, host or organization ID"
        };
        var list = new ListView
        {
            View = View.Details, HeaderStyle = ColumnHeaderStyle.Nonclickable,
            AccessibleName = "Available Dataverse environments", MultiSelect = false, FullRowSelect = true,
            HideSelection = false, Width = Width, Height = 154, ShowItemToolTips = true
        };
        list.Columns.Add("Environment", 251);
        list.Columns.Add("Dataverse host", 320);
        var summary = Caption("");
        var label = new TextBox { Width = Width, AccessibleName = "Environment name", MaxLength = 81 };
        dialog.Body.Controls.AddRange([search, list, summary, Caption("Environment name  ·  optional"), label]);
        var access = dialog.TraceAccess("Metadata");
        var remember = new CheckBox { AutoSize = true, Text = "Remember this environment on this PC", Checked = true };
        var keep = new CheckBox { AutoSize = true, Text = "Remember Microsoft sign-in for this environment" };
        var storage = Caption("");
        var error = Caption("", Color.FromArgb(161, 32, 37));
        error.AccessibleRole = AccessibleRole.Alert;
        dialog.Body.Controls.AddRange([remember, keep, storage, error]);
        DataverseEnvironment? selected = null;
        void Retention()
        {
            keep.Enabled = selected != null && remember.Checked;
            if (!keep.Enabled) keep.Checked = false;
            storage.Text = !remember.Checked ? "Use only for this session. Saved settings stay unchanged." :
                "Updates this environment across Studio desktop apps. " + (keep.Checked
                    ? "Windows will protect the sign-in for your Windows account."
                    : "Any previously saved sign-in stays unchanged.");
        }
        void Pick(DataverseEnvironment? item)
        {
            selected = item;
            label.Enabled = access.Enabled = remember.Enabled = dialog.Confirm.Enabled = item != null;
            label.Text = item == null ? "" : Name(item);
            summary.Text = item != null ? $"{item.ResourceOrigin.Host}  ·  Organization  {item.OrganizationId:D}" :
                environments.Count == 0 ? "No environments found. Try another tenant or add an environment by URL." :
                list.Items.Count == 0 ? "No matches. Try another name or clear the search." :
                "Select an environment. Studio will verify trace access when you connect.";
            error.Text = "";
            access.SelectedIndex = 0;
            keep.Checked = false;
            Retention();
        }
        void RefreshList()
        {
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (var item in Search(environments, tenant, search.Text))
                    list.Items.Add(new ListViewItem(new[] { Name(item), item.ResourceOrigin.Host })
                    {
                        Tag = item, ToolTipText = $"{Name(item)}\n{item.ResourceOrigin.Host}\n{item.OrganizationId:D}"
                    });
            }
            finally { list.EndUpdate(); }
            Pick(null);
        }
        list.SelectedIndexChanged += (_, _) =>
            Pick(list.SelectedItems.Count == 1 ? (DataverseEnvironment?)list.SelectedItems[0].Tag : null);
        search.TextChanged += (_, _) => RefreshList();
        remember.CheckedChanged += (_, _) => Retention();
        keep.CheckedChanged += (_, _) => Retention();
        dialog.Confirm.Click += (_, _) =>
        {
            if (selected == null) return;
            try
            {
                var candidate = Select(selected, label.Text, Level(access), remember.Checked, keep.Checked);
                if (!ConfirmAccess(dialog, candidate.AccessLevel, selected.ResourceOrigin, candidate.RememberEnvironment, ct))
                    return;
                answer = candidate;
                dialog.DialogResult = DialogResult.OK;
            }
            catch (InvalidOperationException ex)
            {
                error.Text = ex.Message;
                dialog.Body.ScrollControlIntoView(error);
                label.Focus();
            }
        };
        RefreshList();
        if (!dialog.Open(owner, ct) || answer == null) throw new OperationCanceledException();
        return answer;
    }

    internal static string ChangeAccess(IWin32Window owner, DesktopProfile profile, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var dialog = new Window("Change trace access", "Save and reconnect", 382);
        dialog.Body.Controls.AddRange([
            Caption(profile.DisplayName ?? "Saved environment", Accent),
            Caption($"{profile.Origin.Host}\nOrganization  {profile.OrganizationId:D}")
        ]);
        var access = dialog.TraceAccess(profile.AccessLevel);
        dialog.Body.Controls.Add(Caption("Studio will reconnect using your saved settings and replace the current investigation. " +
            "This updates the saved environment across Studio desktop apps. Dataverse permissions stay unchanged."));
        dialog.Confirm.Enabled = false;
        access.SelectedIndexChanged += (_, _) => dialog.Confirm.Enabled = Level(access) != profile.AccessLevel;
        dialog.Confirm.Click += (_, _) =>
        {
            if (ConfirmAccess(dialog, Level(access), profile.Origin, true, ct))
                dialog.DialogResult = DialogResult.OK;
        };
        if (!dialog.Open(owner, ct)) throw new OperationCanceledException();
        return Level(access);
    }

    private static string Level(ComboBox choice) => NativeTraceAccess.Level(choice.SelectedIndex);

    // Use an owned, cancellable native dialog for every opt-in, including a saved
    // sign-in. Declining leaves the caller's settings unchanged and editable.
    internal static bool ConfirmAccess(IWin32Window owner, string access, Uri origin, bool remember, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return false;
        if (access != "Unmasked") return access is "Metadata" or "Classify" or "Detail";
        using var warning = new Window("Show unmasked details?", "Show unmasked", 322, declineByDefault: true);
        warning.Body.Controls.AddRange([
            Caption(origin.Host, Accent),
            Caption("Original trace messages and exception details may reveal credentials, personal data and customer " +
                "information. Stop screen sharing before viewing them.", Color.FromArgb(161, 32, 37)),
            Caption("Unmasked access ends when you reconnect, switch environments, sign out or close this app. " +
                (remember ? "Studio will save Masked details for this environment." : "Saved settings stay unchanged."))
        ]);
        warning.Confirm.DialogResult = DialogResult.OK;
        try { return warning.Open(owner, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
    }

    private static Label Caption(string text, Color? color = null) => new()
    {
        Text = text, ForeColor = color ?? Muted, MaximumSize = new Size(Width, 0),
        AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 4, 3, 3)
    };

    private sealed class Window : Form
    {
        private readonly Font normal = new("Segoe UI", 10);
        private readonly Font title = new("Segoe UI", 16, FontStyle.Bold);
        internal readonly FlowLayoutPanel Body = new()
        {
            Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Padding = new Padding(22, 14, 14, 14)
        };
        internal readonly FlowLayoutPanel Actions = new()
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Height = 64, BackColor = Color.FromArgb(243, 247, 250), Padding = new Padding(20, 10, 20, 10)
        };
        internal readonly Button Confirm = new()
        {
            Width = 177, Height = 36, FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White, BackColor = Accent, UseVisualStyleBackColor = false
        };

        internal Window(string heading, string action, int height, bool declineByDefault = false)
        {
            Text = "Dataverse Studio  ·  " + heading;
            ShowIcon = ShowInTaskbar = MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(666, height);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.White;
            ForeColor = Color.FromArgb(25, 47, 67);
            Font = normal;
            Body.Controls.Add(new Label { Text = heading, Font = title, AutoSize = true });
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 92, Height = 36 };
            Confirm.Text = action;
            Actions.Controls.AddRange([Confirm, cancel]);
            Controls.AddRange([Body, Actions]);
            CancelButton = cancel;
            if (declineByDefault)
            {
                cancel.Text = "No";
                AcceptButton = cancel;
                Shown += (_, _) => cancel.Select();
            }
        }

        internal ComboBox TraceAccess(string current)
        {
            var choice = new ComboBox
            {
                Width = DiscoveryPrompt.Width, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Trace access"
            };
            choice.Items.AddRange(NativeTraceAccess.Captions);
            var help = Caption("");
            choice.SelectedIndexChanged += (_, _) => help.Text = Level(choice) switch
            {
                "Classify" => "Studio reads exception details to check for failures and shows only the status.",
                "Detail" => "Studio masks sensitive values in messages and exceptions. Review the text before sharing.",
                "Unmasked" => "Original text may contain sensitive data. If saved, this environment will use Masked details next time.",
                _ => "See plug-ins, timing and correlations. Studio skips message and exception text."
            };
            choice.SelectedIndex = Math.Max(0, NativeTraceAccess.Index(current));
            Body.Controls.AddRange([Caption("Trace access"), choice, help]);
            return choice;
        }

        internal bool Open(IWin32Window owner, CancellationToken ct)
        {
            MaximumSize = Screen.FromHandle(owner.Handle).WorkingArea.Size;
            void Cancel()
            {
                try { BeginInvoke(() => DialogResult = DialogResult.Cancel); }
                catch (InvalidOperationException) { /* Already closed or about to show. */ }
            }
            Shown += (_, _) => { if (ct.IsCancellationRequested) Cancel(); };
            using var registration = ct.Register(Cancel);
            var result = ShowDialog(owner);
            ct.ThrowIfCancellationRequested();
            return result == DialogResult.OK;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { normal.Dispose(); title.Dispose(); }
        }
    }
}
