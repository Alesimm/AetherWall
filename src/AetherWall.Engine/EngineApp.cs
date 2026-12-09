using System.Diagnostics;
using System.Runtime.InteropServices;
using AetherWall.Core;
using AetherWall.Engine.Interop;
using Windows.UI.Composition;

namespace AetherWall.Engine;

/// <summary>
/// The engine: one thread, one message loop. It shows what state.json says, pauses when nobody can see
/// it, and exits by itself when there is nothing left to show.
/// </summary>
internal sealed unsafe class EngineApp
{
    private const uint ReloadMessage = Native.WM_APP + 2;
    private const nuint PollTimer = 1, ReloadTimer = 2, ReattachTimer = 3, TrimTimer = 4;
    private static readonly Guid ConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");

    private readonly JsonStore<AppState> _stateStore = Stores.State();
    private readonly DesktopHost _host = new();
    private readonly FullscreenWatcher _fullscreen = new();
    private readonly Dictionary<string, WallpaperWindow> _windows = new(StringComparer.OrdinalIgnoreCase);
    private readonly uint _taskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");

    private AppState _state = new();
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private Compositor? _compositor;
    private ImageSurfaceFactory? _surfaces;
    private TrayIcon? _tray;
    private nint _hwnd;
    private bool _userPaused, _locked, _displayOff, _suspended;

    public void Run()
    {
        var dispatcherQueue = CompositionInterop.EnsureDispatcherQueue();
        _compositor = new Compositor();
        _surfaces = new ImageSurfaceFactory(_compositor);

        // Hidden top-level window: receives broadcasts (display change, Explorer restart), timers and tray clicks.
        _hwnd = WindowClass.Create("AetherWall Engine", Native.WS_EX_TOOLWINDOW, Native.WS_POPUP, 0, 0, 0, 0, OnMessage);
        _tray = new TrayIcon(_hwnd);

        Native.WTSRegisterSessionNotification(_hwnd, 0 /* this session only */);
        var powerNotification = Native.RegisterPowerSettingNotification(_hwnd, ConsoleDisplayState, 0);
        Native.WinEventProc foregroundChanged = (_, _, _, _, _, _, _) => RefreshPause();
        var hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, 0, foregroundChanged,
            0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
        Native.SetTimer(_hwnd, PollTimer, 1000, 0);

        Directory.CreateDirectory(Path.GetDirectoryName(_stateStore.Path)!);
        using var watcher = new FileSystemWatcher(Path.GetDirectoryName(_stateStore.Path)!, Path.GetFileName(_stateStore.Path))
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        FileSystemEventHandler onChanged = (_, _) => Native.PostMessageW(_hwnd, ReloadMessage, 0, 0);
        watcher.Changed += onChanged;
        watcher.Created += onChanged;
        watcher.Renamed += (_, _) => Native.PostMessageW(_hwnd, ReloadMessage, 0, 0);

        if (!_host.Attach())
        {
            Log.Error("Cannot attach to the desktop; exiting.");
        }
        else
        {
            Reconcile();
            if (_windows.Count > 0)
            {
                while (Native.GetMessageW(out var msg, 0, 0, 0) > 0)
                {
                    Native.TranslateMessage(msg);
                    Native.DispatchMessageW(msg);
                }
            }
        }

        foreach (var window in _windows.Values)
        {
            window.Dispose();
        }

        _windows.Clear();
        Native.UnhookWinEvent(hook);
        GC.KeepAlive(foregroundChanged);
        Native.UnregisterPowerSettingNotification(powerNotification);
        Native.WTSUnRegisterSessionNotification(_hwnd);
        _tray.Dispose();
        WindowClass.Destroy(_hwnd);
        _surfaces.Dispose();
        _compositor.Dispose();
        Marshal.Release(dispatcherQueue);
        Log.Info("Engine stopped");
    }

    private nint? OnMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (message == _taskbarCreated)
        {
            // Explorer restarted: our child windows died with the old desktop. Give it a moment, then rebuild.
            Log.Info("Explorer restarted");
            Native.SetTimer(_hwnd, ReattachTimer, 2000, 0);
            return 0;
        }

        switch (message)
        {
            case ReloadMessage:
            case Native.WM_DISPLAYCHANGE:
                Native.SetTimer(_hwnd, ReloadTimer, message == ReloadMessage ? 120u : 800u, 0); // debounce
                return 0;

            case Native.WM_TIMER when wParam == ReloadTimer:
                Native.KillTimer(_hwnd, ReloadTimer);
                Reconcile();
                return 0;

            case Native.WM_TIMER when wParam == TrimTimer:
                // Loading is over (decoded images are on the GPU now): hand the leftover memory back to Windows.
                Native.KillTimer(_hwnd, TrimTimer);
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                return 0;

            case Native.WM_TIMER when wParam == ReattachTimer:
                Native.KillTimer(_hwnd, ReattachTimer);
                Reattach();
                return 0;

            case Native.WM_TIMER when wParam == PollTimer:
                if (_windows.Count > 0 && _windows.Values.Any(w => !w.IsAlive))
                {
                    Log.Warn("Wallpaper window lost; rebuilding");
                    Reattach();
                }
                else if (_surfaces!.IsDeviceLost)
                {
                    // GPU driver restarted or updated: image surfaces are gone, build them again.
                    Log.Warn("Graphics device lost; rebuilding");
                    _surfaces.Reset();
                    Reattach();
                }
                else
                {
                    RefreshPause();
                }

                return 0;

            case Native.WM_WTSSESSION_CHANGE:
                if (wParam is Native.WTS_SESSION_LOCK or Native.WTS_SESSION_UNLOCK)
                {
                    _locked = wParam == Native.WTS_SESSION_LOCK;
                    RefreshPause();
                }

                return 0;

            case Native.WM_POWERBROADCAST:
                if (wParam == Native.PBT_POWERSETTINGCHANGE && lParam != 0)
                {
                    var setting = (Native.POWERBROADCAST_SETTING*)lParam;
                    if (setting->PowerSetting == ConsoleDisplayState)
                    {
                        _displayOff = setting->Data == 0;
                    }
                }
                else if (wParam == Native.PBT_APMSUSPEND)
                {
                    _suspended = true;
                }
                else if (wParam == Native.PBT_APMRESUMEAUTOMATIC)
                {
                    _suspended = false;
                }

                RefreshPause();
                return 1;

            case TrayIcon.CallbackMessage:
                OnTray((uint)Native.LowWord(lParam));
                return 0;

            case Native.WM_DESTROY:
                Native.PostQuitMessage(0);
                return 0;

            default:
                return null;
        }
    }

    private void OnTray(uint mouseMessage)
    {
        if (mouseMessage == Native.WM_LBUTTONDBLCLK)
        {
            OpenApp();
        }
        else if (mouseMessage is Native.WM_RBUTTONUP or Native.WM_CONTEXTMENU)
        {
            switch (_tray!.ShowMenu(_userPaused))
            {
                case TrayCommand.OpenApp:
                    OpenApp();
                    break;
                case TrayCommand.TogglePause:
                    _userPaused = !_userPaused;
                    RefreshPause();
                    break;
                case TrayCommand.Exit:
                    Native.PostQuitMessage(0);
                    break;
            }
        }
    }

    private static void OpenApp()
    {
        if (Environment.ProcessPath is { } exe)
        {
            try
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.Error("Cannot open the app", ex);
            }
        }
    }

    private void Reattach()
    {
        foreach (var window in _windows.Values)
        {
            window.Dispose();
        }

        _windows.Clear();
        _tray?.Show();
        if (_host.Attach())
        {
            Reconcile();
        }
        else
        {
            Native.SetTimer(_hwnd, ReattachTimer, 3000, 0); // Explorer is not back yet
        }
    }

    /// <summary>Makes the windows match state.json and the monitors that exist right now.</summary>
    private void Reconcile()
    {
        _state = _stateStore.Load();
        _monitors = Monitors.Enumerate();

        var wanted = new Dictionary<string, (MonitorInfo Monitor, string Path, WallpaperKind Kind)>(StringComparer.OrdinalIgnoreCase);
        foreach (var monitor in _monitors)
        {
            if (_state.Assignments.TryGetValue(monitor.DeviceName, out var path)
                && MediaFormats.TryGetKind(path, out var kind)
                && File.Exists(path))
            {
                wanted[monitor.DeviceName] = (monitor, path, kind);
            }
        }

        foreach (var (device, window) in _windows.ToArray())
        {
            if (!wanted.TryGetValue(device, out var w)
                || !string.Equals(w.Path, window.Path, StringComparison.OrdinalIgnoreCase)
                || w.Monitor.Bounds != window.Monitor.Bounds
                || !window.IsAlive)
            {
                window.Dispose();
                _windows.Remove(device);
            }
        }

        foreach (var (device, w) in wanted)
        {
            if (_windows.TryGetValue(device, out var existing))
            {
                existing.SetMuted(_state.Muted);
                continue;
            }

            try
            {
                _windows[device] = new WallpaperWindow(_host, w.Monitor, w.Path, w.Kind, _compositor!, _surfaces!, _state.Muted);
                Log.Info($"Wallpaper on {device}: {Path.GetFileName(w.Path)} ({w.Kind})");
            }
            catch (Exception ex)
            {
                Log.Error($"Cannot show '{Path.GetFileName(w.Path)}' on {device}", ex);
            }
        }

        if (_windows.Count == 0)
        {
            Log.Info("Nothing to show; engine exits");
            Native.PostQuitMessage(0);
            return;
        }

        Native.SetTimer(_hwnd, TrimTimer, 5000, 0);
        RefreshPause();
    }

    private void RefreshPause()
    {
        _fullscreen.Poll(_monitors);

        foreach (var (device, window) in _windows)
        {
            window.SetPaused(PausePolicy.ShouldPause(new PauseInputs(
                UserPaused: _userPaused,
                SessionLocked: _locked,
                DisplayOff: _displayOff || _suspended,
                CoveredByFullscreenWindow: _fullscreen.IsCovered(device),
                PauseOnFullscreenEnabled: _state.PauseOnFullscreen)));
        }
    }
}
