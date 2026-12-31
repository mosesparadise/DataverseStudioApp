using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Studio.Desktop;

namespace Studio.Wpf;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var host = new DesktopHost("WPF", args);
        if (!host.IsPrimary) return 0;

        var app = new Application();
        using var view = new WebView2();
        var window = new Window
        {
            Title = "Dataverse Studio · WPF", Content = view, MinWidth = 360, MinHeight = 480,
            Width = Math.Min(1360, SystemParameters.WorkArea.Width),
            Height = Math.Min(860, SystemParameters.WorkArea.Height),
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        WebViewBridge? bridge = null;
        window.Closed += (_, _) => bridge?.Dispose();
        host.Activate += () => window.Dispatcher.InvokeAsync(() =>
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
            view.Focus();
        });
        host.Close += () => window.Dispatcher.InvokeAsync(window.Close);
        host.Send += json => window.Dispatcher.InvokeAsync(() =>
        {
            if (window.IsLoaded) bridge?.Send(json);
        });
        window.Loaded += async (_, _) =>
        {
            try
            {
                // WPF sizes the outer window. Match the Avalonia client area after measuring the frame.
                var area = SystemParameters.WorkArea;
                window.Width = Math.Min(area.Width, window.ActualWidth - view.ActualWidth + Math.Min(1360, area.Width - 24));
                window.Height = Math.Min(area.Height, window.ActualHeight - view.ActualHeight + Math.Min(860, area.Height - 56));
                host.Attach(new WindowInteropHelper(window).Handle);
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: host.Profile);
                await view.EnsureCoreWebView2Async(environment);
                if (!window.IsLoaded) return;
                bridge = WebViewBridge.Configure(view.CoreWebView2, host);
                view.Focus();
            }
            catch (Exception ex)
            {
                host.Fail(ex.GetType().Name);
                if (!host.Automated) MessageBox.Show(window,
                    "Studio could not start the viewer. Check the WebView2 Runtime and the packaged interface.",
                    "Dataverse Studio", MessageBoxButton.OK, MessageBoxImage.Error);
                window.Close();
            }
        };
        return app.Run(window);
    }
}
