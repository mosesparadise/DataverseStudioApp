namespace Studio.Identity;

// The WebView asks the native host to open this dialog. No renderer or IPC payload ever
// receives the string, an inline secret or access to the clipboard.
internal static class ConnectionPrompt
{
    private static readonly Color Ink = Color.FromArgb(25, 47, 67);
    private static readonly Color Muted = Color.FromArgb(67, 86, 106);
    private static readonly Color Accent = Color.FromArgb(0, 100, 93);

    private sealed class MaskedBox : TextBox
    {
        protected override void WndProc(ref Message m)
        {
            const int Cut = 0x0300, Copy = 0x0301;
            if (m.Msg is Cut or Copy) return;
            base.WndProc(ref m);
        }
    }

    internal static ConnectionInput Show(IWin32Window owner, CancellationToken ct,
        string? setupMethod = null, string? suggestedClient = null)
    {
        ct.ThrowIfCancellationRequested();
        var guided = setupMethod != null;
        var personal = setupMethod is "microsoft" or "browser";
        var (heading, guidance) = setupMethod switch
        {
            "microsoft" => ("Microsoft account", "Use your work or school account. Windows will ask you to choose an account after review."),
            "browser" => ("Microsoft in browser", "Sign in through your default browser after review, then return to Studio."),
            "secret" => ("Client secret", "Use the application ID of your Dataverse application user. Enter the secret in the next secure prompt after review."),
            "installed" => ("Installed certificate", "After review, choose a certificate from your Windows Personal store. The private key stays in the store."),
            "pfx" => ("PFX certificate", "After review, choose a password-protected PFX or P12 file and enter its password in Windows."),
            _ => ("Connection string", "Paste one line. Your input stays masked. Use Add environment to choose a different sign-in method.")
        };
        using var normal = new Font("Segoe UI", 10);
        using var title = new Font("Segoe UI", 16, FontStyle.Bold);
        using var bold = new Font(normal, FontStyle.Bold);
        using var dialog = new Form
        {
            Text = "Dataverse Studio  ·  " + heading,
            ShowIcon = false, ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(588, 620), AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi,
            BackColor = Color.White, ForeColor = Ink, Font = normal
        };
        var edit = Page();
        var review = Page();
        review.Visible = false;
        TextBox paste = guided ? new TextBox
        {
            AccessibleName = "Environment URL", PlaceholderText = "https://yourorg.crm.dynamics.com",
            AutoCompleteMode = AutoCompleteMode.None, Width = 528, MaxLength = 513, TabIndex = 0
        } : new MaskedBox
        {
            AccessibleName = "Connection string or environment URL",
            UseSystemPasswordChar = true, ImeMode = ImeMode.Disable, AutoCompleteMode = AutoCompleteMode.None,
            Width = 528, MaxLength = ConnectionInput.MaxLength + 1, TabIndex = 0
        };
        var client = new TextBox
        {
            Width = 528, AccessibleName = "Client ID", MaxLength = 64, TabIndex = 1,
            Text = personal ? suggestedClient ?? "" : "",
            PlaceholderText = guided ? "Application (client) ID from Microsoft Entra" : "Optional if included in your connection string"
        };
        using var tenant = new TextBox { Width = 528, AccessibleName = "Resource tenant ID", MaxLength = 64,
            TabIndex = 2, PlaceholderText = "Discover automatically from Dataverse" };
        using var method = Picker("Sign-in method", 2, "Automatic from connection string", "Microsoft account",
            "Microsoft in browser", "Client secret", "Installed certificate", "PFX certificate");
        var label = new TextBox { Width = 528, MaxLength = 81, AccessibleName = "Environment name", TabIndex = 3,
            PlaceholderText = "For example, Development or QA" };
        var access = Picker("Trace access", 4, NativeTraceAccess.Captions);
        var remember = new CheckBox
        {
            Text = "Remember this environment on this PC", AutoSize = true, Checked = true,
            TabIndex = 5, Margin = new Padding(3, 12, 3, 0)
        };
        var error = Caption("", Color.FromArgb(161, 32, 37));
        error.AccessibleRole = AccessibleRole.Alert;
        error.Visible = false;
        edit.Controls.AddRange([
            Caption(heading, Ink, title),
            Caption(guidance, Muted),
            Field(guided ? "Environment URL" : "Connection string or environment URL", bold), paste,
            Field(!guided ? "Client ID  ·  leave blank if included above" :
                !personal ? "Application (client) ID" : suggestedClient == null
                    ? "Desktop client ID" : "Desktop client ID  ·  suggested, check before continuing", bold), client,
            Field(guided ? "Resource tenant ID  ·  optional" : "Sign-in method  ·  defaults to Microsoft for a URL", bold),
            guided ? tenant : method,
            Field("Environment name  ·  optional", bold), label,
            Field("Trace access", bold), access, remember,
            Caption("Saved environments are shared by all three Studio apps for this Windows account. Choose whether to remember sign-in on the next screen.", Muted),
            error
        ]);

        var next = new Button
        {
            Text = "Review", Width = 130, Height = 36, FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White, BackColor = Accent, UseVisualStyleBackColor = false
        };
        var back = new Button { Text = "Back", Visible = false, Width = 92, Height = 36 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 92, Height = 36 };
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Height = 64, BackColor = Color.FromArgb(243, 247, 250), Padding = new Padding(20, 10, 20, 10)
        };
        actions.Controls.AddRange([next, back, cancel]);
        dialog.Controls.AddRange([edit, review, actions]);
        dialog.CancelButton = cancel;
        dialog.AcceptButton = next;
        var target = Caption("", Ink);
        var settings = Caption("", Ink);
        var retention = Caption("", Muted);
        var keepSignIn = new CheckBox
        {
            Text = "Remember sign-in for this environment", AutoSize = true,
            Margin = new Padding(3, 10, 3, 0), TabIndex = 0
        };
        var explanation = Caption("", Muted);
        review.Controls.AddRange([
            Caption("Review your connection", Ink, title),
            Caption("Check the organization and application before you sign in. Studio verifies access before opening any traces.", Muted),
            Field("Environment", bold), target, Field("Application and access", bold), settings,
            Field("What Studio will remember", bold), retention, keepSignIn, explanation
        ]);

        ConnectionInput? pending = null;
        back.Click += (_, _) =>
        {
            pending?.Dispose();
            pending = null;
            review.Visible = back.Visible = false;
            edit.Visible = true;
            next.Text = "Review";
            dialog.AcceptButton = next;
            paste.Focus();
        };
        next.Click += (_, _) =>
        {
            if (pending != null)
            {
                if (!DiscoveryPrompt.ConfirmAccess(dialog, pending.AccessLevel, pending.Origin, pending.RememberEnvironment, ct))
                    return;
                pending.RememberSignIn = pending.RememberEnvironment && keepSignIn.Checked;
                dialog.DialogResult = DialogResult.OK;
                return;
            }
            try
            {
                var choice = method.SelectedIndex switch
                {
                    1 => "microsoft", 2 => "browser", 3 => "secret", 4 => "installed", 5 => "pfx", _ => null
                };
                var level = NativeTraceAccess.Level(access.SelectedIndex);
                var input = guided
                    ? ConnectionInput.FromFields(paste.Text, client.Text, setupMethod!, tenant.Text,
                        label.Text, level, remember.Checked)
                    : ConnectionInput.Parse(paste.Text, client.Text, choice, label.Text, level, remember.Checked);
                pending = input;
                var authentication = input.Method switch
                {
                    "secret" => input.Credential == null ? "Client secret · enter in the next prompt" : "Client secret · included",
                    "installed" => input.Credential == null ? "Installed certificate · choose next" : "Installed certificate · by thumbprint",
                    "pfx" => "PFX certificate · choose next",
                    "browser" => "Microsoft account · browser",
                    _ => "Microsoft account · Windows"
                };
                var name = input.DisplayName == null ? "" : input.DisplayName + "\n";
                target.Text = $"{name}{input.Origin.GetLeftPart(UriPartial.Authority)}\n" +
                    $"Tenant  {input.TenantId?.ToString("D") ?? "Discover from Dataverse"}\n" +
                    $"Organization  {input.OrganizationId?.ToString("D") ?? "Verify after sign-in"}";
                settings.Text = $"Client ID  {input.ClientId:D}\n{authentication}\n{access.Text}";
                retention.Text = input.RememberEnvironment
                    ? "Save this verified environment for all Studio desktop apps. An existing entry for the same environment and client will be updated."
                    : "Use only for this session. Existing saved settings and sign-ins stay unchanged.";
                if (input.RememberEnvironment && level == "Unmasked")
                    retention.Text += " Only Masked details will be remembered.";
                keepSignIn.Checked = false;
                explanation.Visible = keepSignIn.Visible = input.RememberEnvironment;
                explanation.Text = "If selected, Windows protects " + (input.Method switch
                {
                    "secret" => "the client secret",
                    "installed" => "a reference to the installed certificate",
                    "pfx" => "a copy of the certificate and private key",
                    _ => "the Microsoft token cache"
                }) + " for your Windows account. Otherwise, any previously saved sign-in stays unchanged." +
                    (guided ? "" : " Studio never saves the connection string.");
                edit.Visible = error.Visible = false;
                review.Visible = back.Visible = true;
                next.Text = "Connect";
                dialog.AcceptButton = null;
                back.Focus();
            }
            catch (InvalidOperationException ex)
            {
                error.Text = ex.Message;
                error.Visible = true;
                edit.ScrollControlIntoView(error);
                paste.SelectAll();
            }
        };

        void Cancel()
        {
            try { dialog.BeginInvoke(() => dialog.DialogResult = DialogResult.Cancel); }
            catch (InvalidOperationException) { /* The user closed the window first. */ }
        }
        dialog.Shown += (_, _) =>
        {
            if (ct.IsCancellationRequested) Cancel();
            else paste.Focus();
        };
        try
        {
            using var registration = ct.Register(Cancel);
            if (dialog.ShowDialog(owner) != DialogResult.OK || pending == null) throw new OperationCanceledException();
            ct.ThrowIfCancellationRequested();
            var accepted = pending;
            pending = null;
            return accepted;
        }
        finally
        {
            pending?.Dispose();
            paste.Clear();
            paste.ClearUndo();
        }
    }

    private static FlowLayoutPanel Page() => new()
    {
        Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false,
        FlowDirection = FlowDirection.TopDown, Padding = new Padding(22, 14, 14, 14)
    };

    private static ComboBox Picker(string name, int order, params string[] options)
    {
        var box = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 528, AccessibleName = name, TabIndex = order
        };
        box.Items.AddRange(options);
        box.SelectedIndex = 0;
        return box;
    }

    private static Label Field(string text, Font font) => new()
    {
        Text = text, Font = font, AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 11, 3, 0)
    };

    private static Label Caption(string text, Color color, Font? font = null) => new()
    {
        Text = text, ForeColor = color, Font = font, MaximumSize = new Size(528, 0),
        AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 4, 3, 3)
    };
}
