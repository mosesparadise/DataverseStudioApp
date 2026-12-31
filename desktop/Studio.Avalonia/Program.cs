using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Themes.Simple;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;
using Studio.Desktop;

namespace Studio.Avalonia;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var host = new DesktopHost("Avalonia", args);
        if (!host.IsPrimary) return 0;
        return AppBuilder.Configure(() => new StudioApplication(host))
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime([]);
    }
}

internal sealed class StudioApplication(DesktopHost host) : Application
{
    public override void Initialize() => Styles.Add(new SimpleTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new StudioWindow(host);
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed class StudioWindow : Window
{
    private readonly DesktopHost host;
    private readonly NativeWebView view = new() { AdapterPreference = [WebViewAdapterType.WebView2] };
    private WebViewBridge? bridge;
    private bool stopped;

    public StudioWindow(DesktopHost host)
    {
        this.host = host;
        Title = "Dataverse Studio · Avalonia";
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MinWidth = 360;
        MinHeight = 480;
        var screen = Screens.Primary;
        Width = screen is null ? 1360 : Math.Min(1360, screen.WorkingArea.Width / screen.Scaling - 24);
        Height = screen is null ? 860 : Math.Min(860, screen.WorkingArea.Height / screen.Scaling - 56);

        host.Activate += BringForward;
        host.Send += Send;
        host.Close += RequestClose;
        view.EnvironmentRequested += (_, e) =>
        {
            if (e is WindowsWebView2EnvironmentRequestedEventArgs windows)
                windows.UserDataFolder = host.Profile;
        };
        view.AdapterCreated += AttachBrowser;
        view.AdapterDestroyed += (_, _) => DisconnectBrowser();
        view.ProcessTerminated += (_, _) => Fail("The browser stopped. Restart Studio to continue.");
        Opened += (_, _) =>
        {
            try
            {
                host.Attach(TryGetPlatformHandle()!.Handle);
            }
            catch (FileNotFoundException)
            {
                Fail("The Studio interface is missing. Reinstall the application.");
                return;
            }
            Content = view;
            DispatcherTimer.RunOnce(() =>
            {
                if (bridge is null) Fail("Studio requires the Microsoft Edge WebView2 Runtime.");
            }, TimeSpan.FromSeconds(20));
        };
        Closed += (_, _) =>
        {
            stopped = true;
            host.Send -= Send;
            host.Activate -= BringForward;
            host.Close -= RequestClose;
            DisconnectBrowser();
        };
    }

    private void AttachBrowser(object? sender, WebViewAdapterEventArgs e)
    {
        if (stopped) return;
        try
        {
            if (e.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle { CoreWebView2: var pointer } ||
                pointer == 0)
            {
                Fail("Studio requires the Microsoft Edge WebView2 Runtime.");
                return;
            }
            // NativeWebView 12.1.2 forwards the message body without its sender URI.
            // Use Microsoft's managed wrapper for the adapter's borrowed COM handle.
            var browser = CoreWebView2.CreateFromComICoreWebView2(pointer);
            browser.NavigationCompleted += OnLoaded;
            bridge = WebViewBridge.Configure(browser, host);
        }
        catch (Exception error)
        {
            Fail("Studio could not initialise WebView2. Check the runtime and the app installation.",
                error.GetType().Name);
        }
    }

    private void OnLoaded(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        // A blocked second navigation must not replace a functioning viewer with an error.
        if (sender is CoreWebView2 browser) browser.NavigationCompleted -= OnLoaded;
        if (!e.IsSuccess || e.HttpStatusCode >= 400)
            Fail("Unable to load the packaged Studio interface.");
        else
            view.Focus();
    }

    private void Fail(string message, string? reason = null)
    {
        if (stopped) return;
        stopped = true;
        host.Fail(reason ?? message);
        Dispatcher.UIThread.Post(() =>
        {
            DisconnectBrowser();
            Content = new TextBlock
            {
                Text = message, Margin = new Thickness(24),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
        });
    }

    private void DisconnectBrowser()
    {
        bridge?.Dispose();
        bridge = null;
    }

    private void Send(string json) => Dispatcher.UIThread.Post(() =>
    {
        if (!stopped) bridge?.Send(json);
    });

    private void BringForward() => Dispatcher.UIThread.Post(() =>
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        view.Focus();
    });

    private void RequestClose() => Dispatcher.UIThread.Post(Close);
}
