using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace Studio.Desktop;

// Activation carries only a user-visible link. Even a local sender cannot issue commands or open a target.
internal sealed class Activation : IDisposable
{
    private readonly Mutex instance;
    private readonly CancellationTokenSource stopping = new();
    private readonly string channel;
    private readonly string scheme;
    internal bool Primary { get; }
    internal string? Initial { get; }

    internal Activation(string candidate, string[] args, string mode, Guid? isolatedChannel = null, bool localTest = false)
    {
        scheme = DesktopSession.Scheme(candidate);
        channel = $"{scheme}-desktop-v1-{WindowsIdentity.GetCurrent().User!.Value}-{(localTest ? "test" : mode)}";
        if (isolatedChannel is Guid id) channel += id.ToString("N");
        instance = new Mutex(false, @"Local\" + channel, out var primary);
        Primary = primary;
        Initial = args.Length == 1 && Valid(args[0]) ? args[0] : null;
        if (Primary || mode != "") return;
        using var client = new NamedPipeClientStream(".", channel, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        try
        {
            client.Connect(2500);
            client.Write(Encoding.ASCII.GetBytes(Initial ?? "activate"));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { }
    }

    private bool Valid(string input) => input.Length < 512 && input.StartsWith(scheme + "://", StringComparison.Ordinal)
        && input.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is ':' or '/' or '-');

    internal async Task ListenAsync(Action<string?> accept)
    {
        var ct = stopping.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(channel, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var buffer = new byte[512];
                int read = 0;
                while (read < buffer.Length)
                {
                    var n = await pipe.ReadAsync(buffer.AsMemory(read), timeout.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    read += n;
                }
                var link = Encoding.ASCII.GetString(buffer, 0, read);
                if (!ct.IsCancellationRequested && (Valid(link) || link == "activate"))
                    accept(link == "activate" ? null : link);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { if (!ct.IsCancellationRequested) await Task.Delay(200).ConfigureAwait(false); }
        }
    }

    public void Dispose()
    {
        stopping.Cancel();
        stopping.Dispose();
        instance.Dispose();
    }
}
