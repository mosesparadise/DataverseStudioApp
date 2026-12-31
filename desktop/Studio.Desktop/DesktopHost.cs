using System.Diagnostics;
using System.Text.Json;
using Studio.Dataverse;

namespace Studio.Desktop;

public sealed class DesktopHost : IDisposable
{
    public const string Document = "https://studio.local/index.html";
    private readonly string candidate, mode, folder;
    private readonly Activation activation;
    private readonly DesktopSession? session;
    private readonly Timer? expiry;
    private readonly Dictionary<string, object> samples = [];
    private readonly Queue<string> links = new();
    private readonly DateTime started = Process.GetCurrentProcess().StartTime.ToUniversalTime();
    private bool ready;
    private int finished;
    private volatile bool disposed;
    private double launch;
    public string Assets => Path.Combine(AppContext.BaseDirectory, "wwwroot");
    public string Profile { get; }
    public bool IsPrimary => activation.Primary;
    public bool Automated => mode.Length > 0;
    public Func<int[]> BrowserProcesses { get; set; } = () => [];
    public string BrowserVersion { get; set; } = "";
    public event Action<string>? Send;
    public event Action? Activate;
    public event Action? Close;

    internal static bool LocalTestEnabled(string? requested)
    {
#if DEBUG
        return requested == "1";
#else
        return false;
#endif
    }

    internal static string DataFolder(string local, string candidate, bool smoke, string? requested)
    {
        var root = "DataverseStudio.Desktop";
#if DEBUG
        if (!smoke && LocalTestEnabled(requested)) root = "DataverseStudio.Trial";
#endif
        return Path.Combine(local, root, candidate, smoke ? "smoke" : "interactive");
    }

    public DesktopHost(string candidate, string[] args)
    {
        this.candidate = candidate;
        mode = args.Length == 1 && args[0] == "--smoke" ? "smoke" : "";
        var requested = Environment.GetEnvironmentVariable("STUDIO_DESKTOP_LOCAL_TEST");
        var localTest = !Automated && LocalTestEnabled(requested);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        folder = DataFolder(local, candidate, Automated, requested);
        Profile = Path.Combine(folder, "WebView2");
        activation = new Activation(candidate, args, mode, localTest: localTest);
        if (!IsPrimary) return;
        Directory.CreateDirectory(folder);
        var shared = Automated || localTest ? null : Path.Combine(local, "DataverseStudio.Desktop", "shared");
        session = new DesktopSession(candidate, folder, mode, localTest, shared);
        session.Changed += () => Emit(new { @event = "refresh" });
        expiry = new Timer(_ => session.Expire(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        if (activation.Initial != null) links.Enqueue(activation.Initial);
        if (!Automated) _ = activation.ListenAsync(OnActivation);
    }

    public void Attach(nint hwnd)
    {
        session!.Owner = hwnd;
        if (!File.Exists(Path.Combine(Assets, "index.html"))) throw new FileNotFoundException("Missing packaged UI.");
    }

    private void OnActivation(string? link)
    {
        lock (links)
        {
            if (disposed) return;
            Activate?.Invoke();
            if (link == null) return;
            if (ready) Emit(new { @event = "link", link });
            else if (links.Count < 4) links.Enqueue(link);
        }
    }

    private void Ready()
    {
        lock (links)
        {
            if (ready) return;
            ready = true;
            launch = Math.Round((DateTime.UtcNow - started).TotalMilliseconds, 1);
            if (Automated) samples["startup"] = Measurements.Sample(BrowserProcesses());
            while (links.TryDequeue(out var link)) Emit(new { @event = "link", link });
        }
    }

    private void Emit(object payload)
    {
        if (!disposed) Send?.Invoke(JsonSerializer.Serialize(payload, JsonSerializerOptions.Web));
    }

    public void Receive(string source, string json)
    {
        if (source == Document && json.Length <= 20_480 && !disposed) _ = HandleAsync(json);
    }

    private async Task HandleAsync(string json)
    {
        int id = 0;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            id = root.GetProperty("id").GetInt32();
            if (id < 1) return;
            var body = root.GetProperty("body");
            string action = root.GetProperty("action").GetString() ?? "";
            object result = new { };
            switch (action)
            {
                case "ready": Ready(); break;
                case "finish" when Automated: Complete(body); break;
                default: result = await session!.RunAsync(action, body); break;
            }
            Emit(new { id, result });
        }
        catch (Exception error)
        {
            string safe = error switch
            {
                DesktopError => error.Message,
                OperationCanceledException => "Request cancelled.",
                DataverseException { StatusCode: 404 } => "The trace is unavailable.",
                DataverseException => "The approved Dataverse read could not be completed.",
                _ => "Studio could not process this request."
            };
            if (id > 0) Emit(new { id, error = safe });
        }
    }

    private void Complete(object result)
    {
        if (!Automated || Interlocked.Exchange(ref finished, 1) != 0) return;
        try
        {
            var path = Path.Combine(folder, "result.json");
            var output = new { candidate, mode, launchMs = launch, runtime = BrowserVersion, samples, result };
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(output, JsonSerializerOptions.Web));
            File.Move(path + ".tmp", path, true);
        }
        finally { Close?.Invoke(); }
    }

    public void Fail(string reason)
    {
        if (Automated) Complete(new { error = reason });
    }

    public void Dispose()
    {
        disposed = true;
        expiry?.Dispose();
        session?.Dispose();
        activation.Dispose();
    }
}
