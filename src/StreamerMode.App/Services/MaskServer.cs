using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using StreamerMode.Core.Stream;

namespace StreamerMode.App.Services;

/// <summary>
/// Kleiner Webserver nur für diesen PC (127.0.0.1): liefert die Masken-Seite für die Browser-Ebene in
/// Meld Studio, Streamlabs, XSplit &amp; Co. und schickt ihr laufend die Balken (Server-Sent Events).
/// </summary>
public sealed class MaskServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Stream> _clients = new();
    private readonly object _lock = new();
    private string _last = MaskPage.ToJson(Array.Empty<Core.Detection.PixelRect>(), 1, 1, "#000000");

    public int Port { get; }
    public string Url => $"http://localhost:{Port}/";
    public string? Error { get; }

    /// <summary>Wie viele Browser-Ebenen gerade verbunden sind.</summary>
    public int ClientCount { get { lock (_lock) return _clients.Count; } }

    public event Action? ClientsChanged;

    public MaskServer(int port)
    {
        Port = port;
        _listener = new TcpListener(IPAddress.Loopback, port);
        try
        {
            _listener.Start();
            _ = Task.Run(AcceptLoopAsync);
            Log.Write("Masken-Seite: " + Url);
        }
        catch (Exception ex)
        {
            Error = $"Port {port} ist belegt ({ex.Message}).";
            Log.Write("Masken-Seite: " + Error);
        }
    }

    /// <summary>Neue Balken an alle verbundenen Ebenen schicken (nur wenn sich etwas geändert hat).</summary>
    public void Update(string json)
    {
        List<Stream> clients;
        lock (_lock)
        {
            if (json == _last) return;
            _last = json;
            clients = _clients.ToList();
        }
        var bytes = Encoding.UTF8.GetBytes("data: " + json + "\n\n");
        foreach (var c in clients) _ = WriteAsync(c, bytes);
    }

    private async Task WriteAsync(Stream s, byte[] bytes)
    {
        try { await s.WriteAsync(bytes, _cts.Token); await s.FlushAsync(_cts.Token); }
        catch { Remove(s); }
    }

    private void Remove(Stream s)
    {
        bool removed;
        lock (_lock) removed = _clients.Remove(s);
        if (removed) { try { s.Dispose(); } catch { } ClientsChanged?.Invoke(); }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        client.NoDelay = true;
        var stream = client.GetStream();
        try
        {
            var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
            var requestLine = await reader.ReadLineAsync(_cts.Token) ?? "";
            string? line;
            while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(_cts.Token))) { } // Kopfzeilen überspringen
            var path = requestLine.Split(' ').ElementAtOrDefault(1) ?? "/";

            if (path.StartsWith("/events"))
            {
                var head = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\nAccess-Control-Allow-Origin: *\r\n\r\n";
                string first;
                lock (_lock) first = _last;
                await stream.WriteAsync(Encoding.UTF8.GetBytes(head + "retry: 1000\ndata: " + first + "\n\n"), _cts.Token);
                int count;
                lock (_lock) { _clients.Add(stream); count = _clients.Count; }
                Log.Write($"Browser-Ebene verbunden ({count})");
                ClientsChanged?.Invoke();
                // Verbindung offen halten; alle 15 s ein Lebenszeichen, damit tote Verbindungen auffallen
                while (!_cts.IsCancellationRequested)
                {
                    await Task.Delay(15000, _cts.Token);
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(": ping\n\n"), _cts.Token);
                }
            }
            else
            {
                bool isPage = path == "/" || path.StartsWith("/?");
                bool isState = path.StartsWith("/state");
                string text;
                lock (_lock) text = isPage ? MaskPage.HtmlWith(_last) : isState ? $"{{\"clients\":{_clients.Count},\"masks\":{_last}}}" : "Nicht gefunden";
                var body = Encoding.UTF8.GetBytes(text);
                var status = isPage || isState ? "200 OK" : "404 Not Found";
                var type = isState ? "application/json" : "text/html";
                var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), _cts.Token);
                await stream.WriteAsync(body, _cts.Token);
                client.Dispose();
            }
        }
        catch
        {
            Remove(stream);
            client.Dispose();
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        lock (_lock) { foreach (var c in _clients) { try { c.Dispose(); } catch { } } _clients.Clear(); }
    }
}
