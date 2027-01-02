using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Studio.Desktop;

namespace Studio.Electron;

// Only the trusted main process can supply this window. The actual MSAL
// parent remains a local HWND in the sidecar, owned by the Electron viewer.
internal sealed record ViewerWindow(nint Handle, int ProcessId, string Version) : IWin32Window
{
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint handle, out uint processId);

    [DllImport("user32.dll")]
    private static extern int IsWindowVisible(nint handle);

    [DllImport("user32.dll")]
    private static extern int IsIconic(nint handle);

    internal bool MatchesProcess => Handle != 0 && GetWindowThreadProcessId(Handle, out uint actual) != 0
        && actual == ProcessId;

    internal bool TryShow(Form owner)
    {
        // The viewer starts hidden, so check visibility only on a user request.
        if (!MatchesProcess || IsWindowVisible(Handle) == 0 || IsIconic(Handle) != 0) return false;
        var area = Screen.FromHandle(Handle).WorkingArea;
        owner.Location = new Point(area.Left + (area.Width - owner.Width) / 2,
            area.Top + (area.Height - owner.Height) / 2);
        owner.Show(this);
        if (IsWindowVisible(owner.Handle) == 0) return false;
        owner.Activate();
        owner.Update();
        return true;
    }
}

internal static class Program
{
    // The first line comes from the native Electron main process before any page
    // is loaded. Never accept a prompt owner or a command line from JavaScript.
    private static ViewerWindow CheckWindow(string? firstLine)
    {
        if (firstLine is null or { Length: > 512 }) throw new InvalidDataException();
        using var handshake = JsonDocument.Parse(firstLine);
        var data = handshake.RootElement;
        var hwnd = nint.Parse(data.GetProperty("hwnd").GetString()!);
        var pid = data.GetProperty("pid").GetInt32();
        var viewer = new ViewerWindow(hwnd, pid, Version.Parse(data.GetProperty("version").GetString()!).ToString());
        if (!viewer.MatchesProcess) throw new InvalidDataException();
        using var main = Process.GetProcessById(pid);
        var expectedPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "Studio.Electron.exe"));
        if (!string.Equals(main.MainModule?.FileName, expectedPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        return viewer;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            var viewer = CheckWindow(input.ReadLine());
            ApplicationConfiguration.Initialize();
            using var host = new DesktopHost("Electron", args) { BrowserVersion = "Electron " + viewer.Version };
            if (!host.IsPrimary) return 0;
            using var context = new NativeSession(host, viewer, input, output);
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
    private readonly ViewerWindow viewer;
    private readonly StreamReader input;
    private readonly TextWriter output;
    private readonly Form owner = new()
    {
        Text = "Dataverse Studio · Sign in", ShowIcon = false,
        StartPosition = FormStartPosition.Manual, ClientSize = new Size(380, 88),
        ControlBox = false, FormBorderStyle = FormBorderStyle.FixedDialog,
        Controls = { new Label {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
            Text = "Complete the connection request to return to Studio."
        } }
    };
    private int? connecting;
    private bool stopping;
    public int ExitCode { get; private set; }

    public NativeSession(DesktopHost host, ViewerWindow viewer, StreamReader input, TextWriter output)
    {
        this.host = host;
        this.viewer = viewer;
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
                var prompt = action == "audit" && request.RootElement.GetProperty("body")
                    .TryGetProperty("op",out var op) && op.GetString() is "reveal" or "export";
                if ((action == "connect" || prompt) && !host.Automated && connecting is null)
                {
                    connecting = request.RootElement.GetProperty("id").GetInt32();
                    if (!viewer.TryShow(owner))
                    {
                        Reply(JsonSerializer.Serialize(new
                        {
                            id = connecting,
                            error = "Studio could not display the sign-in window. Restore the Electron window and try again."
                        }));
                        continue;
                    }
                    // Re-read the local HWND after Show in case WinForms recreated it.
                    host.Attach(owner.Handle);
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
