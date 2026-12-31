using Microsoft.Web.WebView2.Core;

namespace Studio.Desktop;

// Both candidates use the same local origin, WebView2 settings and message checks.
internal sealed class WebViewBridge(CoreWebView2 browser, DesktopHost host) : IDisposable
{
    internal const string Document = DesktopHost.Document;
    private bool subscribed;
    private bool navigationStarted;

    internal static WebViewBridge Configure(CoreWebView2 browser, DesktopHost host)
    {
        host.BrowserProcesses = () => browser.Environment.GetProcessInfos().Select(p => p.ProcessId).ToArray();
        host.BrowserVersion = browser.Environment.BrowserVersionString;
        var settings = browser.Settings;
        settings.AreHostObjectsAllowed = false;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsWebMessageEnabled = true;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        browser.SetVirtualHostNameToFolderMapping("studio.local", host.Assets, CoreWebView2HostResourceAccessKind.Deny);
        var bridge = new WebViewBridge(browser, host);
        browser.NavigationStarting += bridge.RestrictNavigation;
        browser.NewWindowRequested += BlockWindow;
        browser.DownloadStarting += CancelDownload;
        browser.PermissionRequested += DenyPermission;
        browser.FrameNavigationStarting += BlockFrame;
        browser.WebMessageReceived += bridge.Receive;
        bridge.subscribed = true;
        browser.Navigate(Document);
        return bridge;
    }

    private void RestrictNavigation(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (navigationStarted || args.IsRedirected || args.Uri != Document) args.Cancel = true;
        else navigationStarted = true;
    }

    private static void BlockWindow(object? sender, CoreWebView2NewWindowRequestedEventArgs args)
        => args.Handled = true;

    private static void CancelDownload(object? sender, CoreWebView2DownloadStartingEventArgs args)
    {
        args.Handled = true;
        args.Cancel = true;
    }

    private static void DenyPermission(object? sender, CoreWebView2PermissionRequestedEventArgs args)
        => args.State = CoreWebView2PermissionState.Deny;

    private static void BlockFrame(object? sender, CoreWebView2NavigationStartingEventArgs args)
        => args.Cancel = true;

    private void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!subscribed || args.Source != Document || browser.Source != Document) return;
        host.Receive(args.Source, args.WebMessageAsJson);
    }

    // Both hosts deliver replies on their UI thread. A queued response must
    // never reach a different document if the original viewer has gone away.
    public void Send(string json)
    {
        if (subscribed && browser.Source == Document) browser.PostWebMessageAsJson(json);
    }

    public void Dispose()
    {
        if (!subscribed) return;
        subscribed = false;
        try
        {
            browser.WebMessageReceived -= Receive;
            browser.NavigationStarting -= RestrictNavigation;
            browser.NewWindowRequested -= BlockWindow;
            browser.FrameNavigationStarting -= BlockFrame;
            browser.PermissionRequested -= DenyPermission;
            browser.DownloadStarting -= CancelDownload;
        }
        catch (InvalidOperationException)
        {
            // The controller can close before NativeWebView reports adapter teardown.
        }
    }
}
