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
    private readonly WallpaperRequest _request;
    private readonly Action<string?> _reportProblem;
    private readonly string _controlTitle;
    private readonly ResolvedWebWallpaper? _resolved;
    private Process? _process;
    private bool _muted;
    private bool _paused;
    private bool _deepSuspended;
    private bool _disposed;

    public WebRenderer(WallpaperRequest request, bool muted, Action<string?> reportProblem)
    {
        _request = request;
        _muted = muted;
        _reportProblem = reportProblem;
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

        _resolved = result.Package;
        _reportProblem(null);
        LaunchHost();
    }

    public bool IsAnimated => true;

    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }

        _paused = paused;
        PostControl(WebHostRunner.PauseMessage, paused ? 1u : 0u);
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

    public nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam) =>
        message == Native.WM_ERASEBKGND ? 1 : null;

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
        psi.ArgumentList.Add("--parent-pid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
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
            _process.Dispose();
            _process = null;
        }
    }

    private void PostControl(uint message, nuint wParam)
    {
        var hwnd = Native.FindWindowW(null, _controlTitle);
        if (hwnd != 0)
        {
            Native.PostMessageW(hwnd, message, wParam, 0);
        }
    }
}
