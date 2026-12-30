using System.Diagnostics;
using AetherWall.Core;
using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

/// <summary>
/// Supervises one isolated WebHost child process (--webhost) for a web wallpaper (.awp or .html).
/// Refuses to launch unapproved or invalid packages, suspends Chromium on pause, and terminates
/// the entire child process tree on deep suspend to release 100% of Chromium memory (ADR-0004).
/// </summary>
internal sealed class WebRenderer : IWallpaperRenderer
{
    private const nuint HostTimer = 92;
    private const uint HostPollMs = 500;
    private const int MaxRestarts = 2;

    private readonly nint _window;
    private readonly WallpaperRequest _request;
    private readonly Action<string?> _reportProblem;
    private readonly string _controlTitle;
    private readonly TimeSpan _transition;
    private readonly ResolvedWebWallpaper? _resolved;
    private Process? _process;
    private nint _control;
    private int _restarts;
    private bool _muted;
    private bool _paused;
    private bool _deepSuspended;
    private bool _disposed;

    public WebRenderer(nint window, WallpaperRequest request, bool muted, Action<string?> reportProblem, TimeSpan transition = default)
    {
        _window = window;
        _request = request;
        _muted = muted;
        _reportProblem = reportProblem;
        _transition = transition;
        _controlTitle = $"AetherWall.WebHost.{Guid.NewGuid():N}";

        if (!request.WebApproved)
        {
            _reportProblem($"«{Path.GetFileName(request.Path)}» es un fondo web y requiere tu aprobación antes de ejecutarse.");
            return;
        }

        var result = AwpPackage.Resolve(request.Path);
        if (!result.Ok || result.Package is null)
        {
            _reportProblem(result.Error ?? $"No se puede validar el fondo web «{Path.GetFileName(request.Path)}».");
            return;
        }

        if (request.ContentHash is not null && result.Package.ContentHash != request.ContentHash)
        {
            _reportProblem($"«{Path.GetFileName(request.Path)}» cambió. Vuelve a aplicarlo para aprobarlo.");
            return;
        }

        _resolved = result.Package;
        _reportProblem(null);
        LaunchHost();
    }

    public bool IsAnimated => true;

    /// <summary>La página vive en la ventana del WebHost, que hace su propio fundido: está lista cuando ya es opaca.</summary>
    public bool HasPicture =>
        (_control != 0 || (_process is not null && (_control = WindowFinder.FindByTitle(_controlTitle)) != 0))
        && Native.GetLayeredWindowAttributes(_control, out _, out var alpha, out _) && alpha == byte.MaxValue;

    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }

        _paused = paused;
        PostControl(WebHostRunner.PauseMessage, paused ? 1u : 0u);
        // Si la ventana aún no existe, el temporizador enviará el estado en cuanto aparezca.
    }

    public void SetMuted(bool muted)
    {
        if (_muted == muted)
        {
            return;
        }

        _muted = muted;
        PostControl(WebHostRunner.MuteMessage, muted ? 1u : 0u);
    }

    public void SetVolume(int volume)
    {
    }

    public void SetDeepSuspended(bool suspended)
    {
        if (_deepSuspended == suspended || _disposed || _resolved is null)
        {
            return;
        }

        _deepSuspended = suspended;
        if (suspended)
        {
            StopHost();
            Log.Info($"Web wallpaper '{_resolved.Id}' deep-suspended (WebHost process terminated)");
        }
        else
        {
            LaunchHost();
            Log.Info($"Web wallpaper '{_resolved.Id}' resumed (WebHost process respawned)");
        }
    }

    public nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (message == Native.WM_TIMER && wParam == HostTimer)
        {
            WatchHost();
            return 0;
        }

        return message == Native.WM_ERASEBKGND ? 1 : null;
    }

    /// <summary>Corre en el hilo del motor: entrega el estado al WebHost y vigila que siga vivo.</summary>
    private void WatchHost()
    {
        if (_process is null)
        {
            return;
        }

        if (_process.HasExited)
        {
            Log.Warn($"WebHost for '{_resolved!.Id}' exited unexpectedly (code {_process.ExitCode})");
            ForgetHost();
            if (_restarts++ < MaxRestarts)
            {
                LaunchHost();
            }
            else
            {
                _reportProblem($"El fondo web «{Path.GetFileName(_request.Path)}» se cerró varias veces y no se pudo recuperar.");
            }

            return;
        }

        if (_control == 0 && (_control = WindowFinder.FindByTitle(_controlTitle)) != 0)
        {
            PostControl(WebHostRunner.PauseMessage, _paused ? 1u : 0u);
            PostControl(WebHostRunner.MuteMessage, _muted ? 1u : 0u);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        StopHost();
    }

    private void LaunchHost()
    {
        if (_resolved is null || _process is not null || EngineHost.ResolveAppExecutable() is not { } exe)
        {
            return;
        }

        var b = _request.Monitor.Bounds;
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        psi.ArgumentList.Add(WebHostRunner.CommandLineSwitch);
        psi.ArgumentList.Add("--id");
        psi.ArgumentList.Add(_resolved.Id);
        psi.ArgumentList.Add("--dir");
        psi.ArgumentList.Add(_resolved.RootDir);
        psi.ArgumentList.Add("--entry");
        psi.ArgumentList.Add(_resolved.EntryRelativePath);
        psi.ArgumentList.Add("--bounds");
        psi.ArgumentList.Add($"{b.Left},{b.Top},{b.Right},{b.Bottom}");
        psi.ArgumentList.Add("--muted");
        psi.ArgumentList.Add(_muted ? "1" : "0");
        psi.ArgumentList.Add("--paused");
        psi.ArgumentList.Add(_paused ? "1" : "0");
        psi.ArgumentList.Add("--parent-pid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--transition");
        psi.ArgumentList.Add(((int)_transition.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--control-title");
        psi.ArgumentList.Add(_controlTitle);

        if (_resolved.Manifest.Permissions.Count > 0)
        {
            psi.ArgumentList.Add("--permissions");
            psi.ArgumentList.Add(string.Join(';', _resolved.Manifest.Permissions));
        }

        try
        {
            _process = Process.Start(psi);
            Native.SetTimer(_window, HostTimer, HostPollMs, 0);
            Log.Info($"Spawned WebHost pid={_process?.Id} for '{_resolved.Id}'");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("Cannot start WebHost process", ex);
            _reportProblem($"No se pudo iniciar el entorno aislado para «{Path.GetFileName(_request.Path)}».");
        }
    }

    private void StopHost()
    {
        if (_process is null)
        {
            return;
        }

        try
        {
            PostControl(WebHostRunner.CloseMessage, 0);
            if (!_process.WaitForExit(600))
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
        finally
        {
            ForgetHost();
        }
    }

    private void ForgetHost()
    {
        Native.KillTimer(_window, HostTimer);
        _process?.Dispose();
        _process = null;
        _control = 0;
    }

    private void PostControl(uint message, nuint wParam)
    {
        if (_control == 0)
        {
            _control = WindowFinder.FindByTitle(_controlTitle);
        }

        if (_control != 0)
        {
            Native.PostMessageW(_control, message, wParam, 0);
        }
    }
}
