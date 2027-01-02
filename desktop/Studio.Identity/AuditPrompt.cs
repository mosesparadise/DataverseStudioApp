using Microsoft.Identity.Client;

namespace Studio.Identity;

public static class AuditPrompt
{
    public static Task<bool> ConfirmAsync(nint owner, string text, CancellationToken ct) =>
        IdentityPrompt.RunAsync(owner, window => MessageBox.Show(window,text,"Dataverse Studio · Audit Explorer",
            MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2) == DialogResult.Yes,ct);

    public static Task<string?> SaveAsync(nint owner,string extension,CancellationToken ct) =>
        IdentityPrompt.RunAsync(owner,window =>
        {
            using var watch = IdentityPrompt.WatchPicker(window,ct);
            using var dialog = new SaveFileDialog
            {
                FileName = $"Audit report.{extension}", DefaultExt = extension, AddExtension = true,
                Filter = $"Audit report (*.{extension})|*.{extension}", RestoreDirectory = true, OverwritePrompt = true
            };
            return dialog.ShowDialog(window) == DialogResult.OK &&
                Path.GetExtension(dialog.FileName).Equals("." + extension,StringComparison.OrdinalIgnoreCase)
                ? dialog.FileName : null;
        },ct);

    public static async Task<AuthenticationResult> SignInAsync(nint owner,Guid tenant,Guid client,Guid api,CancellationToken ct)
    {
        IdentityPrompt.RequireOwner(owner);
        var msal = PublicClientApplicationBuilder.Create(client.ToString("D"))
            .WithAuthority(AzureCloudInstance.AzurePublic,tenant).WithRedirectUri("http://localhost").Build();
        var result = await msal.AcquireTokenInteractive([$"api://{api:D}/Audit.Access"])
            .WithPrompt(Prompt.SelectAccount).WithUseEmbeddedWebView(false).WithParentActivityOrWindow(owner).ExecuteAsync(ct);
        if (!Guid.TryParse(result.TenantId,out var tid) || tid != tenant ||
            !Guid.TryParse(result.UniqueId,out var oid) || oid == Guid.Empty)
            throw new InvalidOperationException("Use a Microsoft account in the selected directory.");
        return result;
    }
}
