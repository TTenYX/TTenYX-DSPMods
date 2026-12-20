using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;

namespace DashboardWeb;

/// <summary>
/// Tiny read-only HTTP/1.1 server (one request per connection). It never touches Unity objects;
/// all game data comes from snapshots prepared on the main thread.
/// </summary>
internal sealed class WebServer
{
    private const int MaxConnections = 16;
    private const int MaxRequestBytes = 16 * 1024;

    private readonly SnapshotService _snapshots;
    private readonly IconService _icons;
    private readonly IPAddress _address;
    private readonly int _port;
    private readonly string _token;
    private readonly string _devAssets;
    private readonly Dictionary<string, byte[]> _assets = new(StringComparer.OrdinalIgnoreCase);
    private TcpListener? _listener;
    private Thread? _acceptThread;
    private volatile bool _running;
    private int _activeConnections;
    private bool _lanAllowed;

    public WebServer(SnapshotService snapshots, IconService icons, IPAddress address, int port, string token, string devAssets)
    {
        _snapshots = snapshots;
        _icons = icons;
        _address = address;
        _port = port;
        _token = token ?? string.Empty;
        _devAssets = (devAssets ?? string.Empty).Trim();
        LoadAssets();
    }

    public bool IsRunning => _running;

    public void Start()
    {
        _lanAllowed = !IPAddress.IsLoopback(_address) && _token.Length > 0;
        _listener = new TcpListener(_address, _port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _listener.Start(32);
        _running = true;
        _acceptThread = new Thread(AcceptLoop)
        {
            IsBackground = true,
            Name = "DashboardWeb.Accept"
        };
        _acceptThread.Start();
    }

    public void Stop()
    {
        _running = false;
        try { _listener?.Stop(); } catch { /* ignored */ }
        _listener = null;
        try { _acceptThread?.Join(500); } catch { /* ignored */ }
        _acceptThread = null;
    }

    private void AcceptLoop()
    {
        while (_running)
        {
            TcpClient client;
            try
            {
                client = _listener!.AcceptTcpClient();
            }
            catch (SocketException)
            {
                if (!_running) return;
                continue;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception)
            {
                if (!_running) return;
                continue;
            }

            if (Interlocked.Increment(ref _activeConnections) > MaxConnections)
            {
                Interlocked.Decrement(ref _activeConnections);
                try { client.Close(); } catch { /* ignored */ }
                continue;
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    HandleClient(client);
                }
                catch (Exception)
                {
                    // A malformed client must never disturb the game.
                }
                finally
                {
                    try { client.Close(); } catch { /* ignored */ }
                    Interlocked.Decrement(ref _activeConnections);
                }
            });
        }
    }

    private void HandleClient(TcpClient client)
    {
        client.ReceiveTimeout = 5000;
        client.SendTimeout = 5000;
        var stream = client.GetStream();
        var endPoint = client.Client.RemoteEndPoint as IPEndPoint;
        bool loopback = endPoint != null && IPAddress.IsLoopback(endPoint.Address);

        var request = ReadRequest(stream);
        if (request == null)
        {
            WriteResponse(stream, 400, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("bad request"), close: true);
            return;
        }

        if (!IsHostAllowed(request.Host, loopback))
        {
            WriteResponse(stream, 421, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("misdirected request"), close: true);
            return;
        }

        if (!loopback)
        {
            if (!_lanAllowed)
            {
                WriteResponse(stream, 403, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("LAN access is disabled"), close: true);
                return;
            }
            string supplied = request.Query.TryGetValue("token", out var q) ? q : request.GetHeader("x-dashboardweb-token") ?? "";
            if (!TokenEquals(supplied, _token))
            {
                WriteResponse(stream, 401, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("access token required"), close: true);
                return;
            }
        }

        if (request.Method != "GET" && request.Method != "HEAD")
        {
            WriteResponse(stream, 405, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("method not allowed"), close: true);
            return;
        }

        bool head = request.Method == "HEAD";
        Route(stream, request, head);
    }

    private void Route(NetworkStream stream, HttpRequest request, bool head)
    {
        string path = request.Path;

        if (path == "/" || path.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
        {
            ServeAsset(stream, "index.html", head);
            return;
        }

        if (path.Equals("/api/v1/snapshot", StringComparison.OrdinalIgnoreCase))
        {
            string page = request.Query.TryGetValue("page", out var p) ? p : string.Empty;
            if (page.Length > 0 && page != "auto" && (page.Length != 2 || page[0] != 'p' || page[1] < '1' || page[1] > '9'))
            {
                WriteResponse(stream, 400, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("invalid page"), head, close: true);
                return;
            }
            bool history = !request.Query.TryGetValue("history", out var h) || h != "0";
            string json = _snapshots.GetSnapshot(page, history, 1500, out bool stale);
            var body = Encoding.UTF8.GetBytes(json);
            WriteResponse(stream, 200, "application/json; charset=utf-8", body, head, close: true,
                extraHeaders: stale ? "X-DashboardWeb-Stale: 1\r\n" : null);
            return;
        }

        if (path.Equals("/api/v1/health", StringComparison.OrdinalIgnoreCase))
        {
            var body = Encoding.UTF8.GetBytes(_snapshots.GetHealthJson());
            WriteResponse(stream, 200, "application/json; charset=utf-8", body, head, close: true);
            return;
        }

        if (path.Equals("/api/v1/icon", StringComparison.OrdinalIgnoreCase))
        {
            string iconRef = request.Query.TryGetValue("ref", out var r) ? r : string.Empty;
            if (!IconService.IsValidRef(iconRef))
            {
                WriteResponse(stream, 400, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("invalid icon ref"), head, close: true);
                return;
            }
            if (_icons.TryGetPng(iconRef, out var png))
            {
                WriteResponse(stream, 200, "image/png", png, head, close: true,
                    extraHeaders: "Cache-Control: public, max-age=86400\r\n");
            }
            else
            {
                _icons.Request(iconRef);
                WriteResponse(stream, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("icon not ready"), head, close: true,
                    extraHeaders: "Retry-After: 1\r\n");
            }
            return;
        }

        if (path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase))
        {
            WriteResponse(stream, 204, "text/plain", Array.Empty<byte>(), head, close: true);
            return;
        }

        string? assetName = AssetNameForPath(path);
        if (assetName != null && _assets.ContainsKey(assetName))
        {
            ServeAsset(stream, assetName, head);
            return;
        }

        WriteResponse(stream, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("not found"), head, close: true);
    }

    private void ServeAsset(NetworkStream stream, string name, bool head)
    {
        if (_devAssets.Length > 0)
        {
            try
            {
                string devPath = Path.Combine(_devAssets, name);
                if (File.Exists(devPath))
                {
                    byte[] devBytes = File.ReadAllBytes(devPath);
                    WriteResponse(stream, 200, ContentTypeOf(name), devBytes, head, close: true,
                        extraHeaders: "Cache-Control: no-cache\r\n");
                    return;
                }
            }
            catch
            {
                // fall back to embedded assets
            }
        }

        if (!_assets.TryGetValue(name, out var bytes))
        {
            WriteResponse(stream, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("not found"), head, close: true);
            return;
        }

        string type = ContentTypeOf(name);
        bool cache = !name.Equals("index.html", StringComparison.OrdinalIgnoreCase);
        WriteResponse(stream, 200, type, bytes, head, close: true,
            extraHeaders: cache ? "Cache-Control: no-cache\r\n" : "Cache-Control: no-cache\r\n");
    }

    private static string? AssetNameForPath(string path)
    {
        if (path.Length < 2) return null;
        string name = path.Substring(1);
        if (name.Contains("..") || name.Contains('/') || name.Contains('\\')) return null;
        foreach (char c in name)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_';
            if (!ok) return null;
        }
        return name;
    }

    private static string ContentTypeOf(string name)
    {
        int dot = name.LastIndexOf('.');
        string ext = dot >= 0 ? name.Substring(dot).ToLowerInvariant() : string.Empty;
        return ext switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".json" => "application/json; charset=utf-8",
            ".ico" => "image/x-icon",
            _ => "application/octet-stream"
        };
    }

    private void LoadAssets()
    {
        var assembly = typeof(WebServer).Assembly;
        foreach (string resource in assembly.GetManifestResourceNames())
        {
            const string prefix = "DashboardWeb.Assets.";
            if (!resource.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string name = resource.Substring(prefix.Length);
            try
            {
                using var source = assembly.GetManifestResourceStream(resource);
                if (source == null) continue;
                using var memory = new MemoryStream();
                source.CopyTo(memory);
                _assets[name] = memory.ToArray();
            }
            catch (Exception ex)
            {
                DashboardWebPlugin.Log?.LogWarning($"DashboardWeb: failed to load embedded asset {name}: {ex.Message}");
            }
        }

        if (!_assets.ContainsKey("index.html"))
        {
            DashboardWebPlugin.Log?.LogError("DashboardWeb: embedded index.html is missing; only the JSON API will be available.");
            _assets["index.html"] = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Dashboard Web</title><p>Web assets are missing from this build.</p>");
        }
    }

    private static HttpRequest? ReadRequest(NetworkStream stream)
    {
        var buffer = new byte[2048];
        var collected = new MemoryStream();
        int headerEnd = -1;
        while (headerEnd < 0 && collected.Length < MaxRequestBytes)
        {
            int read;
            try
            {
                read = stream.Read(buffer, 0, buffer.Length);
            }
            catch
            {
                return null;
            }
            if (read <= 0) return null;
            collected.Write(buffer, 0, read);
            headerEnd = IndexOfHeaderEnd(collected.GetBuffer(), (int)collected.Length);
        }
        if (headerEnd < 0) return null;

        string text = Encoding.ASCII.GetString(collected.GetBuffer(), 0, headerEnd);
        string[] lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
        if (lines.Length == 0) return null;

        string[] requestLine = lines[0].Split(' ');
        if (requestLine.Length < 2) return null;
        string method = requestLine[0];
        string target = requestLine[1];

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            string key = lines[i].Substring(0, colon).Trim();
            string value = lines[i].Substring(colon + 1).Trim();
            headers[key] = value;
        }

        string path = target;
        string query = string.Empty;
        int question = target.IndexOf('?');
        if (question >= 0)
        {
            path = target.Substring(0, question);
            query = target.Substring(question + 1);
        }

        string decodedPath;
        try { decodedPath = Uri.UnescapeDataString(path); }
        catch { decodedPath = path; }
        return new HttpRequest(method, decodedPath, ParseQuery(query), headers);
    }

    private static int IndexOfHeaderEnd(byte[] buffer, int length)
    {
        for (int i = 3; i < length; i++)
        {
            if (buffer[i - 3] == '\r' && buffer[i - 2] == '\n' && buffer[i - 1] == '\r' && buffer[i] == '\n')
                return i - 3;
        }
        return -1;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (query.Length == 0) return result;
        foreach (string pair in query.Split('&'))
        {
            if (pair.Length == 0) continue;
            int eq = pair.IndexOf('=');
            if (eq < 0)
            {
                result[Uri.UnescapeDataString(pair)] = string.Empty;
            }
            else
            {
                result[Uri.UnescapeDataString(pair.Substring(0, eq))] = Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
        }
        return result;
    }

    private static bool TokenEquals(string a, string b)
    {
        if (a.Length != b.Length) return false;
        int diff = 0;
        for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
        return diff == 0;
    }

    private static bool IsHostAllowed(string host, bool loopback)
    {
        if (string.IsNullOrEmpty(host)) return loopback;
        string name = host;
        int colon = host.LastIndexOf(':');
        if (colon > 0 && host.IndexOf(']') < colon) name = host.Substring(0, colon);
        if (name.StartsWith("[") && name.EndsWith("]")) name = name.Substring(1, name.Length - 2);
        if (name.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(name, out _);
    }

    private static void WriteResponse(NetworkStream stream, int status, string contentType, byte[] body, bool head = false,
        bool close = true, string? extraHeaders = null)
    {
        var sb = new StringBuilder(256);
        sb.Append("HTTP/1.1 ").Append(status).Append(' ').Append(Reason(status)).Append("\r\n");
        sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
        sb.Append("Content-Length: ").Append(body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        if (extraHeaders != null) sb.Append(extraHeaders);
        if (close) sb.Append("Connection: close\r\n");
        sb.Append("\r\n");

        byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        stream.Write(headerBytes, 0, headerBytes.Length);
        if (!head && body.Length > 0) stream.Write(body, 0, body.Length);
        stream.Flush();
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        204 => "No Content",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        421 => "Misdirected Request",
        503 => "Service Unavailable",
        _ => "OK"
    };

    private sealed class HttpRequest
    {
        public readonly string Method;
        public readonly string Path;
        public readonly Dictionary<string, string> Query;
        private readonly Dictionary<string, string> _headers;

        public HttpRequest(string method, string path, Dictionary<string, string> query, Dictionary<string, string> headers)
        {
            Method = method;
            Path = path;
            Query = query;
            _headers = headers;
        }

        public string Host => _headers.TryGetValue("Host", out var host) ? host : string.Empty;

        public string? GetHeader(string name) => _headers.TryGetValue(name, out var value) ? value : null;
    }
}
