using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Studio.Desktop;

namespace Studio.Electron;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint handle, out uint processId);

    // The first line comes from the native Electron main process before any page
    // is loaded. Never accept a prompt owner or a command line from JavaScript.
    private static string CheckWindow(string? firstLine)
    {
        if (firstLine is null or { Length: > 512 }) throw new InvalidDataException();
        using var handshake = JsonDocument.Parse(firstLine);
        var data = handshake.RootElement;
        var hwnd = nint.Parse(data.GetProperty("hwnd").GetString()!);
        var pid = data.GetProperty("pid").GetInt32();
        if (hwnd == 0 || GetWindowThreadProcessId(hwnd, out uint actual) == 0 || actual != pid)
            throw new InvalidDataException();
        using var main = Process.GetProcessById(pid);
        var expectedPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "Studio.Electron.exe"));
        if (!string.Equals(main.MainModule?.FileName, expectedPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        return Version.Parse(data.GetProperty("version").GetString()!).ToString();
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            var version = CheckWindow(input.ReadLine());
            ApplicationConfiguration.Initialize();
            using var host = new DesktopHost("Electron", args) { BrowserVersion = "Electron " + version };
            if (!host.IsPrimary) return 0;
            using var context = new NativeSession(host, input, output);
            Application.Run(context);
            return context.ExitCode;
        }
        catch (Exception)
        {
            // Never write diagnostic text, arguments or exception details to the message pipe.
            return 1;
        }
    }
}

// A WinForms owner in the same process as Microsoft authentication is required
// by the broker and the desktop credential prompts. It is hidden between requests.
internal sealed class NativeSession : ApplicationContext
{
    private readonly DesktopHost host;
    private readonly StreamReader input;
    private readonly TextWriter output;
    private readonly Form owner = new()
    {
        Text = "Dataverse Studio · Sign in", ShowIcon = false,
        StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(380, 88),
        ControlBox = false, FormBorderStyle = FormBorderStyle.FixedDialog,
        Controls = { new Label {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
            Text = "Complete the connection request to return to Studio."
        } }
    };
    private int? connecting;
    private bool stopping;
    public int ExitCode { get; private set; }

    public NativeSession(DesktopHost host, StreamReader input, TextWriter output)
    {
        this.host = host;
        this.input = input;
        this.output = output;
        host.Attach(owner.Handle);
        host.Send += Reply;
        host.Activate += Activate;
        host.Close += Close;
        owner.FormClosing += (_, e) => e.Cancel = !stopping && e.CloseReason == CloseReason.UserClosing;
        owner.BeginInvoke(() => _ = ReadAsync());
    }

    private async Task ReadAsync()
    {
        try
        {
            output.WriteLine("""{"event":"attached"}""");
            while (!stopping && await input.ReadLineAsync() is { } line)
            {
                if (line.Length > 20480) throw new InvalidDataException();
                using var request = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 8 });
                var action = request.RootElement.GetProperty("action").GetString();
                if (action == "connect" && !host.Automated && connecting is null)
                {
                    connecting = request.RootElement.GetProperty("id").GetInt32();
                    owner.Show();
                    owner.Activate();
                }
                // The Electron main process verifies the frame and local document.
                // DesktopHost uses its canonical document identifier for all transports.
                host.Receive(DesktopHost.Document, line);
            }
        }
        catch (Exception) { ExitCode = 1; }
        finally { Stop(); }
    }

    private void Reply(string json)
    {
        if (stopping) return;
        if (owner.InvokeRequired) { owner.BeginInvoke(() => Reply(json)); return; }
        if (connecting is int expected)
        {
            using var reply = JsonDocument.Parse(json);
            if (reply.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == expected)
            {
                connecting = null;
                owner.Hide();
            }
        }
        try { output.WriteLine(json); }
        catch (IOException) { Stop(); }
    }

    private void Activate() => Reply("""{"event":"activate"}""");
    private void Close()
    {
        Reply("""{"event":"close"}""");
        Stop();
    }

    private void Stop()
    {
        if (stopping) return;
        stopping = true;
        host.Send -= Reply;
        host.Activate -= Activate;
        host.Close -= Close;
        owner.Dispose();
        ExitThread();
    }
}
