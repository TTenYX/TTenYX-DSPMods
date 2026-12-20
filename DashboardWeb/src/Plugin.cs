using System;
using System.IO;
using System.Net;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace DashboardWeb;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class DashboardWebPlugin : BaseUnityPlugin
{
    public const string PluginGuid = "TTenYX.DashboardWeb";
    public const string PluginName = "Dashboard Web";
    public const string PluginVersion = "0.1.0";

    internal static ManualLogSource? Log;

    internal static ConfigEntry<bool>? CfgEnabled;
    internal static ConfigEntry<int>? CfgPort;
    internal static ConfigEntry<string>? CfgListen;
    internal static ConfigEntry<string>? CfgToken;
    internal static ConfigEntry<int>? CfgRefreshMs;
    internal static ConfigEntry<bool>? CfgHistory;
    internal static ConfigEntry<int>? CfgHistoryMs;
    internal static ConfigEntry<int>? CfgReferenceMs;
    internal static ConfigEntry<string>? CfgDevAssets;

    internal static SnapshotService? Snapshots;
    internal static IconService? Icons;
    internal static WebServer? Server;
    internal static string BuildTag = "unknown";

    private GameObject? _host;
    private float _nextStartAttempt;

    private void Awake()
    {
        Log = Logger;
        try
        {
            BuildTag = BuildTagOf(typeof(DashboardWebPlugin).Assembly);
        }
        catch
        {
            BuildTag = "unknown";
        }

        CfgEnabled = Config.Bind("Server", "Enabled", true,
            "Start the read-only dashboard web server when the game starts. / 启动只读仪表盘网页服务。");
        CfgPort = Config.Bind("Server", "Port", 18440,
            new ConfigDescription("Listening port (1024-65535). / 监听端口。", new AcceptableValueRange<int>(1024, 65535)));
        CfgListen = Config.Bind("Server", "ListenAddress", "127.0.0.1",
            "Bind address. Keep 127.0.0.1 for this PC only; use 0.0.0.0 or a LAN IP to allow tablets (then AccessToken is required). / 绑定地址；局域网访问须同时设置访问令牌。");
        CfgToken = Config.Bind("Server", "AccessToken", "",
            "Access token required from non-local clients. Leave empty to auto-generate. / 局域网访问令牌；留空自动生成。");
        CfgRefreshMs = Config.Bind("Server", "RefreshMs", 600,
            new ConfigDescription("Target sampling interval in milliseconds while a page is watched. / 网页正在看时目标采样间隔。",
                new AcceptableValueRange<int>(200, 5000)));
        CfgHistory = Config.Bind("Server", "IncludeHistory", true,
            "Include the small bar-chart history arrays. / 是否附带历史柱状数据。");
        CfgDevAssets = Config.Bind("Server", "DevAssets", "",
            "Optional: serve web assets from this folder instead of the embedded copies (development only). / 开发用：从该目录读取网页文件。");
        CfgHistoryMs = Config.Bind("Server", "HistoryRefreshMs", 3000,
            new ConfigDescription("History sampling interval in milliseconds. / 历史柱采样间隔。",
                new AcceptableValueRange<int>(1000, 20000)));
        CfgReferenceMs = Config.Bind("Server", "ReferenceRefreshMs", 30000,
            new ConfigDescription("Minimum delay after a reference-rate batch before another is queued. / 参考速率批次结束后的最小间隔；原版批次每 tick 只处理一个工厂。",
                new AcceptableValueRange<int>(5000, 300000)));

        Snapshots = new SnapshotService();
        Icons = new IconService();

        _host = new GameObject("DashboardWeb.Host");
        _host.hideFlags = HideFlags.HideAndDontSave;
        UnityEngine.Object.DontDestroyOnLoad(_host);
        _host.AddComponent<DashboardWebHost>();

        Logger.LogInfo($"DashboardWeb {PluginVersion} ready; build={BuildTag}; cfg: {Paths.ConfigPath}");
    }

    internal static string BuildTagOf(Assembly assembly)
    {
        try
        {
            var mvid = assembly.ManifestModule.ModuleVersionId.ToString("N");
            return mvid.Substring(0, 8);
        }
        catch
        {
            return "unknown";
        }
    }

    private void Update()
    {
        if (CfgEnabled == null || !CfgEnabled.Value)
        {
            StopServer("disabled");
            return;
        }

        if (Server != null) return;

        float now = Time.realtimeSinceStartup;
        if (now < _nextStartAttempt) return;
        _nextStartAttempt = now + 15f;
        TryStartServer();
    }

    private void TryStartServer()
    {
        try
        {
            string listen = (CfgListen?.Value ?? "127.0.0.1").Trim();
            if (listen.Length == 0) listen = "127.0.0.1";
            if (!IPAddress.TryParse(listen, out var address))
            {
                Logger.LogError($"DashboardWeb: invalid ListenAddress '{listen}'. Use 127.0.0.1 or a LAN IP.");
                return;
            }

            int port = CfgPort?.Value ?? 18440;
            if (port < 1 || port > 65535)
            {
                Logger.LogError($"DashboardWeb: invalid port {port}.");
                return;
            }

            bool allowsNonLoopback = !IPAddress.IsLoopback(address);
            string token = (CfgToken?.Value ?? string.Empty).Trim();
            if (allowsNonLoopback && token.Length == 0)
            {
                token = TokenFile.LoadOrCreate();
                CfgToken!.Value = token;
                Logger.LogWarning("DashboardWeb: LAN access is enabled, so an access token was generated. Share the URL shown below.");
            }

            var server = new WebServer(Snapshots!, Icons!, address, port, token, CfgDevAssets?.Value ?? string.Empty);
            server.Start();
            Server = server;

            string shown = ListenUrl(address, port);
            Logger.LogInfo($"DashboardWeb: listening on {shown}/ — open {shown}/ in a browser{(!IPAddress.IsLoopback(address) ? " (token required for non-local clients)" : string.Empty)}");
            if (!IPAddress.IsLoopback(address)) Logger.LogInfo($"DashboardWeb: LAN token: {token}");
        }
        catch (Exception ex)
        {
            Logger.LogError($"DashboardWeb: failed to start web server: {ex.GetType().Name}: {ex.Message}");
            Server = null;
        }
    }

    internal static string ListenUrl(IPAddress address, int port)
    {
        if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            return $"http://127.0.0.1:{port}";
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            return $"http://[{address}]:{port}";
        return $"http://{address}:{port}";
    }

    private void StopServer(string reason)
    {
        if (Server == null) return;
        try
        {
            Server.Stop();
            Server = null;
            Logger.LogInfo($"DashboardWeb: web server stopped ({reason}).");
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"DashboardWeb: stop failed: {ex.Message}");
        }
    }

    private void OnDestroy()
    {
        StopServer("plugin unloaded");
        if (_host != null) UnityEngine.Object.Destroy(_host);
    }
}

/// <summary>Drives the game-thread side of the web API once per frame.</summary>
internal sealed class DashboardWebHost : MonoBehaviour
{
    private void Update()
    {
        try
        {
            DashboardWebPlugin.Snapshots?.Tick();
            DashboardWebPlugin.Icons?.Tick();
        }
        catch (Exception ex)
        {
            DashboardWebPlugin.Log?.LogWarning($"DashboardWeb tick failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}

/// <summary>Games ship without a writable cfg dir? Keep the generated LAN token in BepInEx\config.</summary>
internal static class TokenFile
{
    private static string PathOf() => System.IO.Path.Combine(Paths.ConfigPath, "DashboardWeb.lan-token.txt");

    public static string LoadOrCreate()
    {
        try
        {
            string path = PathOf();
            if (File.Exists(path))
            {
                string existing = File.ReadAllText(path).Trim();
                if (existing.Length >= 16) return existing;
            }

            byte[] bytes = new byte[18];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            string token = Convert.ToBase64String(bytes).Replace('+', 'a').Replace('/', 'b').Replace('=', 'c');
            File.WriteAllText(path, token);
            return token;
        }
        catch (Exception ex)
        {
            DashboardWebPlugin.Log?.LogWarning($"DashboardWeb: token file unavailable ({ex.Message}); LAN clients cannot be paired.");
            return Guid.NewGuid().ToString("N");
        }
    }
}
