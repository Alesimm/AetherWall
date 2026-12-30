using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using AetherWall.Core;
using AetherWall.Engine.Interop;
using Microsoft.Web.WebView2.Core;
using Windows.UI.Composition;

namespace AetherWall.Engine;

/// <summary>
/// Isolated child process (--webhost) that renders one web wallpaper via WebView2 Composition
/// behind desktop icons. Enforces all security controls from docs/SECURITY.md:
/// - Dedicated WebView2 user-data folder per wallpaper
/// - Virtual HTTPS origin (never file://)
/// - External navigation cancelled, popups denied, downloads cancelled, permissions denied
/// - Network requests blocked (403) unless host is explicitly approved
/// - Parent PID watchdog so no orphaned Chromium processes remain if the engine stops
/// </summary>
public static class WebHostRunner
{
    public const string CommandLineSwitch = "--webhost";
    internal const uint PauseMessage = Native.WM_APP + 30;
    internal const uint MuteMessage = Native.WM_APP + 31;
    internal const uint CloseMessage = Native.WM_APP + 32;
    private const uint RevealedMessage = Native.WM_APP + 33;
    private const nuint WatchdogTimer = 91, RevealTimer = 93;
    private const uint RevealTimeoutMs = 8000;

    public static int Run(string[] args)
    {
        var opts = ParseArgs(args);
        if (opts is null)
        {
            return 2;
        }

        ProcessTuning.ApplyBackgroundPriority();
        Log.Init("webhost-" + opts.Id);
        Log.Info($"WebHost started (pid {Environment.ProcessId}, id={opts.Id}, parent={opts.ParentPid})");

        try
        {
            var runner = new WebHostInstance(opts);
            runner.Run();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("WebHost crashed", ex);
            return 1;
        }
    }

    private static WebHostOptions? ParseArgs(string[] args)
    {
        string? id = null, dir = null, entry = null, boundsStr = null, permsStr = null, title = null;
        var muted = true;
        var paused = false;
        var parentPid = 0;
        var transitionMs = 0;

        for (var i = 0; i < args.Length - 1; i++)
        {
            switch (args[i])
            {
                case "--id": id = args[++i]; break;
                case "--dir": dir = args[++i]; break;
                case "--entry": entry = args[++i]; break;
                case "--bounds": boundsStr = args[++i]; break;
                case "--muted": muted = args[++i] != "0"; break;
                case "--paused": paused = args[++i] != "0"; break;
                case "--parent-pid": int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out parentPid); break;
                case "--transition": int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out transitionMs); break;
                case "--permissions": permsStr = args[++i]; break;
                case "--control-title": title = args[++i]; break;
            }
        }

        if (!AwpPackage.IsSafeId(id) || string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(entry)
            || string.IsNullOrWhiteSpace(boundsStr) || string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var parts = boundsStr.Split(',');
        if (parts.Length != 4
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var left)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var top)
            || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var right)
            || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bottom))
        {
            return null;
        }

        var perms = string.IsNullOrWhiteSpace(permsStr)
            ? []
            : permsStr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(p => WebPermissions.IsValid(p, out _))
                .ToList();

        return new WebHostOptions(id!, dir, entry, new RectI(left, top, right, bottom), muted, paused, parentPid, perms, title,
            TimeSpan.FromMilliseconds(Math.Clamp(transitionMs, 0, AppState.MaxTransitionMs)));
    }

    private sealed record WebHostOptions(
        string Id,
        string RootDir,
        string Entry,
        RectI Bounds,
        bool Muted,
        bool Paused,
        int ParentPid,
        IReadOnlyList<string> Permissions,
        string ControlTitle,
        TimeSpan Transition);

    private sealed class WebHostInstance(WebHostOptions opts)
    {
        private readonly DesktopHost _desktop = new();
        private Compositor? _compositor;
        private WallpaperVisuals? _visuals;
        private CoreWebView2Environment? _env;
        private CoreWebView2CompositionController? _controller;
        private nint _hwnd;
        private WindowFade? _fade;
        private bool _paused = opts.Paused;
        private bool _muted = opts.Muted;
        // Sin el permiso «audio» la página nunca suena.
        private readonly bool _audioAllowed = opts.Permissions.Contains(WebPermissions.Audio);

        public void Run()
        {
            if (!_desktop.Attach())
            {
                Log.Warn("WebHost: could not attach to desktop");
                return;
            }

            var dispatcherQueue = CompositionInterop.EnsureDispatcherQueue();
            _compositor = new Compositor();

            var b = opts.Bounds;
            _hwnd = WindowClass.Create(opts.ControlTitle,
                Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_LAYERED,
                Native.WS_POPUP, b.Left, b.Top, b.Width, b.Height, OnMessage);
            Native.SetLayeredWindowAttributes(_hwnd, 0, 255, Native.LWA_ALPHA);
            _visuals = new WallpaperVisuals(_hwnd, _compositor);
            _desktop.Adopt(_hwnd, b);

            Native.SetTimer(_hwnd, WatchdogTimer, 2000, 0);
            Native.SetTimer(_hwnd, RevealTimer, RevealTimeoutMs, 0); // una página que no termina de cargar también se enseña
            _ = InitializeWebViewAsync();

            while (Native.GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                Native.TranslateMessage(msg);
                Native.DispatchMessageW(msg);
            }

            Native.KillTimer(_hwnd, WatchdogTimer);
            _fade?.Dispose();
            _controller?.Close();
            _controller = null;
            _visuals.Dispose();
            WindowClass.Destroy(_hwnd);
            _compositor.Dispose();
            Marshal.Release(dispatcherQueue);
            Log.Info("WebHost stopped");
        }

        private async Task InitializeWebViewAsync()
        {
            try
            {
                var virtualHost = WebSecurityPolicy.VirtualHostFor(opts.Id);
                var userDataDir = Path.Combine(AppPaths.WebViewCacheDir, opts.Id);
                Directory.CreateDirectory(userDataDir);

                var envOptions = new CoreWebView2EnvironmentOptions
                {
                    AdditionalBrowserArguments = WebSecurityPolicy.BuildBrowserArguments(virtualHost, opts.Permissions),
                };
                _env = await CoreWebView2Environment.CreateAsync(null, userDataDir, envOptions);
                _controller = await _env.CreateCoreWebView2CompositionControllerAsync(_hwnd);
                _controller.RootVisualTarget = _visuals!.Content;
                _controller.Bounds = new System.Drawing.Rectangle(0, 0, opts.Bounds.Width, opts.Bounds.Height);
                _controller.IsVisible = true;

                var webView = _controller.CoreWebView2;
                var settings = webView.Settings;
                settings.AreDevToolsEnabled = false;
                settings.AreDefaultContextMenusEnabled = false;
                settings.AreHostObjectsAllowed = false;
                settings.IsStatusBarEnabled = false;
                settings.IsZoomControlEnabled = false;
                settings.IsBuiltInErrorPageEnabled = false;
                settings.IsGeneralAutofillEnabled = false;
                settings.IsPasswordAutosaveEnabled = false;
                settings.IsScriptEnabled = true;

                webView.SetVirtualHostNameToFolderMapping(virtualHost, opts.RootDir, CoreWebView2HostResourceAccessKind.DenyCors);

                webView.NavigationStarting += (_, e) =>
                {
                    if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri)
                        || !WebSecurityPolicy.IsNavigationAllowed(uri, virtualHost))
                    {
                        Log.Warn($"WebHost blocked navigation to '{e.Uri}'");
                        e.Cancel = true;
                    }
                };

                webView.NavigationCompleted += (_, _) => Reveal();
                webView.NewWindowRequested += (_, e) => e.Handled = true;
                webView.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
                webView.DownloadStarting += (_, e) => e.Cancel = true;

                webView.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                webView.WebResourceRequested += (_, e) =>
                {
                    if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)
                        || !WebSecurityPolicy.IsResourceRequestAllowed(uri, virtualHost, opts.Permissions))
                    {
                        Log.Warn($"WebHost blocked network request to '{e.Request.Uri}'");
                        e.Response = _env!.CreateWebResourceResponse(null, 403, "Forbidden", "Content-Type: text/plain");
                    }
                };

                webView.IsMuted = _muted || !_audioAllowed;
                var startUrl = $"https://{virtualHost}/{opts.Entry.TrimStart('/')}";
                webView.Navigate(startUrl);
                Log.Info($"WebHost navigated to {startUrl}");

                if (_paused)
                {
                    await ApplyPauseAsync(true);
                }
            }
            catch (Exception ex)
            {
                Log.Error("WebHost WebView2 initialization failed", ex);
                Native.PostQuitMessage(1);
            }
        }

        private void Reveal()
        {
            Native.KillTimer(_hwnd, RevealTimer);
            _fade ??= new WindowFade(_hwnd, _paused ? TimeSpan.Zero : opts.Transition, RevealedMessage);
        }

        private async Task ApplyPauseAsync(bool paused)
        {
            if (_controller is null)
            {
                return;
            }

            try
            {
                if (paused)
                {
                    _controller.IsVisible = false;
                    await _controller.CoreWebView2.TrySuspendAsync();
                }
                else
                {
                    _controller.IsVisible = true;
                    _controller.CoreWebView2.Resume();
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                Log.Warn($"WebHost pause transition failed: {ex.Message}");
            }
        }

        private nint? OnMessage(nint hwnd, uint message, nuint wParam, nint lParam)
        {
            switch (message)
            {
                case PauseMessage:
                    var pause = wParam != 0;
                    if (_paused != pause)
                    {
                        _paused = pause;
                        _ = ApplyPauseAsync(pause);
                    }

                    return 0;

                case MuteMessage:
                    _muted = wParam != 0;
                    if (_controller is not null)
                    {
                        _controller.CoreWebView2.IsMuted = _muted || !_audioAllowed;
                    }

                    return 0;

                case CloseMessage:
                case Native.WM_DESTROY:
                    Native.PostQuitMessage(0);
                    return 0;

                case Native.WM_TIMER when wParam == RevealTimer:
                    Reveal();
                    return 0;

                case Native.WM_TIMER when wParam == WatchdogTimer:
                    if (opts.ParentPid > 0 && !IsProcessAlive(opts.ParentPid))
                    {
                        Log.Info("Parent engine exited; WebHost shutting down");
                        Native.PostQuitMessage(0);
                    }

                    return 0;

                default:
                    return null;
            }
        }

        private static bool IsProcessAlive(int pid)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                return !p.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }
}
