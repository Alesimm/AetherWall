using System.Diagnostics;
using System.Runtime.InteropServices;
using AetherWall.Core;
using AetherWall.Engine.Interop;
using Windows.UI.Composition;

namespace AetherWall.Engine;

/// <summary>
/// The engine: one thread, one message loop. It shows what state.json says, pauses and deep-suspends
/// when nobody can see it, serves IPC requests over a per-user named pipe, and exits by itself when
/// there is nothing left to show.
/// </summary>
internal sealed unsafe class EngineApp
{
    private const uint ReloadMessage = Native.WM_APP + 2;
    private const uint SetPausedMessage = Native.WM_APP + 3;
    private const uint ShutdownMessage = Native.WM_APP + 4;
    private const nuint PollTimer = 1, ReloadTimer = 2, ReattachTimer = 3, TrimTimer = 4;
    private const uint PollIntervalMs = 500;
    private static readonly TimeSpan PauseSettleDelay = TimeSpan.FromMilliseconds(700);
    private const int MaxAttachAttempts = 60; // x 2 s: Explorer can take a while to come up right after signing in
    private static readonly Guid ConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");

    private readonly JsonStore<AppState> _stateStore = Stores.State();
    private readonly JsonStore<EngineStatus> _statusStore = Stores.Status();
    private readonly DesktopHost _host = new();
    private readonly Dictionary<string, WallpaperWindow> _windows = new(StringComparer.OrdinalIgnoreCase);
    private readonly uint _taskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Lock _snapshotLock = new();

    private AppState _state = new();
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private Compositor? _compositor;
    private ImageSurfaceFactory? _surfaces;
    private TrayIcon? _tray;
    private IpcServer? _ipc;
    private nint _hwnd;
    private bool _userPaused, _locked, _displayOff, _suspended;
    private int _attachAttempts;
    private string _lastStatus = string.Empty;
    private readonly Dictionary<string, EngineProblem> _missingFiles = new(StringComparer.OrdinalIgnoreCase);
    private IpcResponse _statusSnapshot = new(true);
    private readonly HashSet<string> _waitingFiles = new(StringComparer.OrdinalIgnoreCase);
    private TimeSpan _lastPoll, _slideshowElapsed, _lastFileCheck;
    private bool _desktopVisible;

    public void Run()
    {
        ProcessTuning.ApplyBackgroundPriority();

        var dispatcherQueue = CompositionInterop.EnsureDispatcherQueue();
        _compositor = new Compositor();
        _surfaces = new ImageSurfaceFactory(_compositor);

        // Hidden top-level window: receives broadcasts (display change, Explorer restart), timers and tray clicks.
        _hwnd = WindowClass.Create("AetherWall Engine", Native.WS_EX_TOOLWINDOW, Native.WS_POPUP, 0, 0, 0, 0, OnMessage);
        _tray = new TrayIcon(_hwnd);
        _ipc = new IpcServer(AppPaths.PipeName, HandleIpc);

        Native.WTSRegisterSessionNotification(_hwnd, 0 /* this session only */);
        var powerNotification = Native.RegisterPowerSettingNotification(_hwnd, ConsoleDisplayState, 0);
        Native.WinEventProc windowsChanged = (_, eventId, _, _, _, _, _) =>
        {
            if (eventId is Native.EVENT_SYSTEM_FOREGROUND or Native.EVENT_SYSTEM_MOVESIZEEND
                or Native.EVENT_SYSTEM_MINIMIZESTART or Native.EVENT_SYSTEM_MINIMIZEEND)
            {
                RefreshPause();
            }
        };
        var hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_MINIMIZEEND, 0, windowsChanged,
            0, 0, Native.WINEVENT_OUTOFCONTEXT);
        Native.SetTimer(_hwnd, PollTimer, PollIntervalMs, 0);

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

        Reattach();
        while (Native.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            Native.TranslateMessage(msg);
            Native.DispatchMessageW(msg);
        }

        _ipc.Dispose();
        foreach (var window in _windows.Values)
        {
            window.Dispose();
        }

        _windows.Clear();
        Native.UnhookWinEvent(hook);
        GC.KeepAlive(windowsChanged);
        Native.UnregisterPowerSettingNotification(powerNotification);
        Native.WTSUnRegisterSessionNotification(_hwnd);
        _tray.Dispose();
        WindowClass.Destroy(_hwnd);
        _surfaces.Dispose();
        _compositor.Dispose();
        Marshal.Release(dispatcherQueue);
        WriteStatus();
        Log.Info("Engine stopped");
    }

    private IpcResponse HandleIpc(IpcRequest request)
    {
        switch (request.Command)
        {
            case IpcCommands.Ping:
                return new IpcResponse(true);

            case IpcCommands.Reload:
                Native.PostMessageW(_hwnd, ReloadMessage, 1, 0); // wParam=1 => immediate reconcile
                return new IpcResponse(true);

            case IpcCommands.Status:
                lock (_snapshotLock)
                {
                    return _statusSnapshot with { WorkingSetBytes = Environment.WorkingSet };
                }

            case IpcCommands.SetPaused:
                Native.PostMessageW(_hwnd, SetPausedMessage, request.Paused == true ? 1u : 0u, 0);
                return new IpcResponse(true);

            case IpcCommands.Shutdown:
                Native.PostMessageW(_hwnd, ShutdownMessage, 0, 0);
                return new IpcResponse(true);

            default:
                return new IpcResponse(false, Error: $"Unknown command '{request.Command}'.");
        }
    }

    private nint? OnMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (message == _taskbarCreated)
        {
            Log.Info("Explorer restarted");
            Native.SetTimer(_hwnd, ReattachTimer, 2000, 0);
            return 0;
        }

        switch (message)
        {
            case ReloadMessage:
                if (wParam == 1)
                {
                    Native.KillTimer(_hwnd, ReloadTimer);
                    Reconcile();
                }
                else
                {
                    Native.SetTimer(_hwnd, ReloadTimer, 120u, 0);
                }

                return 0;

            case SetPausedMessage:
                _userPaused = wParam != 0;
                RefreshPause();
                return 0;

            case ShutdownMessage:
                Native.PostQuitMessage(0);
                return 0;

            case Native.WM_DISPLAYCHANGE:
            case Native.WM_SETTINGCHANGE when wParam == Native.SPI_SETWORKAREA:
                Native.SetTimer(_hwnd, ReloadTimer, 800u, 0);
                return 0;

            case Native.WM_TIMER when wParam == ReloadTimer:
                Native.KillTimer(_hwnd, ReloadTimer);
                Reconcile();
                return 0;

            case Native.WM_TIMER when wParam == TrimTimer:
                Native.KillTimer(_hwnd, TrimTimer);
                ProcessTuning.TrimMemory();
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
                    Log.Warn("Graphics device lost; rebuilding");
                    _surfaces.Reset();
                    Reattach();
                }
                else
                {
                    RefreshPause();
                    TickSlideshow();
                    RetryWaitingFiles();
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
            switch (_tray!.ShowMenu(_userPaused, _state.Muted))
            {
                case TrayCommand.NextWallpaper:
                    AdvanceSlideshow();
                    break;
                case TrayCommand.ToggleMute:
                    ToggleMute();
                    break;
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

    private void ToggleMute()
    {
        try
        {
            var state = _stateStore.Load();
            state.Muted = !state.Muted;
            _stateStore.Save(state); // el vigilante del archivo aplica el cambio
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Cannot change the sound setting", ex);
        }
    }

    /// <summary>Cuenta solo el tiempo en que el escritorio se ve: en pausa o bloqueado no avanza.</summary>
    private void TickSlideshow()
    {
        var now = _clock.Elapsed;
        var delta = now - _lastPoll;
        _lastPoll = now;
        if (_state.SlideshowMinutes <= 0 || !_desktopVisible || delta > TimeSpan.FromSeconds(5))
        {
            return;
        }

        _slideshowElapsed += delta;
        if (_slideshowElapsed >= TimeSpan.FromMinutes(_state.SlideshowMinutes))
        {
            AdvanceSlideshow();
        }
    }

    private void AdvanceSlideshow()
    {
        _slideshowElapsed = TimeSpan.Zero;
        try
        {
            var state = _stateStore.Load();
            var candidates = Slideshow.Candidates(Library.OpenDefault(), state);
            if (Slideshow.Advance(state, candidates, Random.Shared))
            {
                _stateStore.Save(state);
                Native.PostMessageW(_hwnd, ReloadMessage, 1, 0);
            }
        }
#pragma warning disable CA1031 // La rotación nunca puede tumbar el motor (biblioteca bloqueada, disco lleno...).
        catch (Exception ex)
        {
            Log.Error("Cannot change to the next wallpaper", ex);
        }
#pragma warning restore CA1031
    }

    /// <summary>Un archivo en un disco que tarda en montarse se muestra en cuanto aparece.</summary>
    private void RetryWaitingFiles()
    {
        if (_waitingFiles.Count == 0 || _clock.Elapsed - _lastFileCheck < TimeSpan.FromSeconds(10))
        {
            return;
        }

        _lastFileCheck = _clock.Elapsed;
        if (_waitingFiles.Any(File.Exists))
        {
            Reconcile();
        }
    }

    private static void OpenApp()
    {
        if (EngineHost.ResolveAppExecutable() is { } exe)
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
            _attachAttempts = 0;
            Reconcile();
        }
        else if (++_attachAttempts < MaxAttachAttempts)
        {
            Native.SetTimer(_hwnd, ReattachTimer, 2000, 0);
        }
        else
        {
            Log.Error("Cannot attach to the desktop; exiting.");
            Native.PostQuitMessage(0);
        }
    }

    /// <summary>Makes the windows match state.json and the monitors that exist right now.</summary>
    private void Reconcile()
    {
        try
        {
            _state = _stateStore.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Archivo ocupado (antivirus, copia de seguridad): sigue lo que hay y se vuelve a intentar.
            Log.Warn($"Cannot read the state file yet: {ex.Message}");
            Native.SetTimer(_hwnd, ReloadTimer, 1000u, 0);
            return;
        }

        _monitors = Monitors.Enumerate();
        _missingFiles.Clear();
        _waitingFiles.Clear();
        var preset = PerformancePreset.For(_state.Profile);

        var wanted = new Dictionary<string, WallpaperRequest>(StringComparer.OrdinalIgnoreCase);
        foreach (var monitor in _monitors)
        {
            if (!_state.TryGetAssignment(monitor.Id, monitor.DeviceName, out var path) || !MediaFormats.TryGetKind(path, out var kind))
            {
                continue;
            }

            if (File.Exists(path))
            {
                var fit = _state.GetFit(monitor.Id);
                var hash = kind == WallpaperKind.Web ? AwpPackage.TryGetContentHash(path) : null;
                var webApproved = kind != WallpaperKind.Web || _state.IsWebApproved(path, hash);
                wanted[monitor.Id] = new WallpaperRequest(monitor, path, kind, fit, preset.GifCacheBudgetBytes, webApproved, preset.ShaderTargetFps, hash);
            }
            else
            {
                _waitingFiles.Add(path);
                _missingFiles[monitor.Id] = new EngineProblem(monitor.ShortName, path,
                    $"No se encuentra «{Path.GetFileName(path)}». ¿Se movió o se borró?");
            }
        }

        // El fondo que se sustituye sigue a la vista hasta que el nuevo esté listo.
        var outgoing = new Dictionary<string, WallpaperWindow>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, window) in _windows.ToArray())
        {
            if (!wanted.TryGetValue(id, out var request)
                || !string.Equals(request.Path, window.Request.Path, StringComparison.OrdinalIgnoreCase)
                || request.Fit != window.Request.Fit
                || request.GifCacheBudgetBytes != window.Request.GifCacheBudgetBytes
                || request.WebApproved != window.Request.WebApproved
                || request.ContentHash != window.Request.ContentHash
                || request.ShaderTargetFps != window.Request.ShaderTargetFps
                || request.Monitor.Bounds != window.Request.Monitor.Bounds
                || !window.IsAlive)
            {
                _windows.Remove(id);
                if (request is not null && window.IsAlive && request.Monitor.Bounds == window.Request.Monitor.Bounds)
                {
                    outgoing[id] = window;
                }
                else
                {
                    window.Dispose();
                }
            }
        }

        foreach (var (id, request) in wanted)
        {
            if (_windows.TryGetValue(id, out var existing))
            {
                existing.UpdateMonitor(request.Monitor); // la barra de tareas pudo cambiar el área de trabajo
                existing.SetMuted(_state.Muted);
                existing.SetVolume(_state.Volume);
                continue;
            }

            outgoing.TryGetValue(id, out var previous);
            _slideshowElapsed = TimeSpan.Zero; // un fondo nuevo empieza su turno completo
            try
            {
                _windows[id] = new WallpaperWindow(_host, request, _compositor!, _surfaces!, _state.Muted, _state.Volume, WriteStatus,
                    TimeSpan.FromMilliseconds(Math.Clamp(_state.TransitionMs, 0, AppState.MaxTransitionMs)), previous);
                Log.Info($"Wallpaper on display {request.Monitor.ShortName}: {Path.GetFileName(request.Path)} ({request.Kind}, {request.Fit})");
            }
            catch (Exception ex)
            {
                previous?.Dispose();
                Log.Error($"Cannot show '{Path.GetFileName(request.Path)}' on display {request.Monitor.ShortName}", ex);
                _missingFiles[id] = new EngineProblem(request.Monitor.ShortName, request.Path,
                    $"No se puede mostrar «{Path.GetFileName(request.Path)}».");
            }
        }

        WriteStatus();
        // Con fondos elegidos el motor se queda, aunque ahora no pueda mostrarlos (monitor desconectado).
        if (_windows.Count == 0 && _state.Assignments.Count == 0)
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
        var preset = PerformancePreset.For(_state.Profile);
        var now = _clock.Elapsed;

        var needsWindowWatch = !_userPaused && !_locked && !_displayOff && !_suspended
            && _windows.Values.Any(w => (w.IsAnimated || _state.SlideshowMinutes > 0) && _state.GetPause(w.Request.Monitor.Id) != PauseMode.Never);
        IReadOnlyList<RectI> opaque = needsWindowWatch ? WindowWatcher.OpaqueWindows() : [];

        var anyDeepSuspendedJustNow = false;
        var anyVisible = false;
        foreach (var window in _windows.Values)
        {
            var monitor = window.Request.Monitor;
            var pauseMode = _state.GetPause(monitor.Id);
            var hidden = needsWindowWatch && PausePolicy.IsHidden(monitor.Bounds, monitor.WorkArea, opaque, pauseMode);
            anyVisible |= !hidden;
            var shouldPause = PausePolicy.ShouldPause(new PauseInputs(
                UserPaused: _userPaused,
                SessionLocked: _locked,
                DisplayOff: _displayOff || _suspended,
                HiddenByWindows: hidden && window.IsAnimated));

            // Window events fire in bursts while windows minimise/restore; a short debounce on pausing keeps the
            // wallpaper from blinking. Pauses requested by the user, lock or display-off apply at once.
            var immediate = _userPaused || _locked || _displayOff || _suspended;
            // Si la pausa la pidió el usuario el escritorio sigue a la vista: no se libera el último fotograma.
            var suspendAfter = _userPaused && !_locked && !_displayOff && !_suspended ? Timeout.InfiniteTimeSpan : preset.DeepSuspendAfter;
            if (window.UpdatePowerState(shouldPause, now, suspendAfter, immediate ? TimeSpan.Zero : PauseSettleDelay))
            {
                anyDeepSuspendedJustNow = true;
            }
        }

        _desktopVisible = anyVisible && !_userPaused && !_locked && !_displayOff && !_suspended;
        if (anyDeepSuspendedJustNow)
        {
            Native.SetTimer(_hwnd, TrimTimer, 1500, 0);
        }

        var allIdle = !_windows.Values.Any(w => w.IsAnimated && w.PowerState == MonitorPowerState.Running);
        var eco = preset.EcoQoS switch
        {
            EcoQoSMode.Always => true,
            EcoQoSMode.WhenPaused => allIdle,
            _ => false,
        };
        ProcessTuning.SetEcoQoS(eco);
        UpdateStatusSnapshot();
    }

    private void UpdateStatusSnapshot()
    {
        var problems = CollectProblems();
        var deepSuspended = _windows.Values.Count(w => w.PowerState == MonitorPowerState.DeepSuspended);
        lock (_snapshotLock)
        {
            _statusSnapshot = new IpcResponse(
                Ok: true,
                Paused: _userPaused,
                ActiveMonitors: _windows.Count,
                DeepSuspendedMonitors: deepSuspended,
                WorkingSetBytes: Environment.WorkingSet,
                Problems: problems);
        }
    }

    private List<EngineProblem> CollectProblems()
    {
        var problems = new List<EngineProblem>();
        problems.AddRange(_missingFiles.Values);
        problems.AddRange(_windows.Values
            .Where(w => w.Problem is not null)
            .Select(w => new EngineProblem(w.Request.Monitor.ShortName, w.Request.Path, w.Problem!)));
        return problems;
    }

    /// <summary>Tells the app what could not be shown. Written only when it changes.</summary>
    private void WriteStatus()
    {
        var status = new EngineStatus { Problems = CollectProblems() };
        UpdateStatusSnapshot();

        var summary = string.Join('\n', status.Problems.Select(p => $"{p.Monitor}|{p.File}|{p.Message}"));
        if (summary == _lastStatus && File.Exists(_statusStore.Path))
        {
            return;
        }

        try
        {
            _statusStore.Save(status);
            _lastStatus = summary; // si falla, se vuelve a escribir la próxima vez
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Cannot write the status file: {ex.Message}");
        }
    }
}
