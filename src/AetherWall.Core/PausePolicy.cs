namespace AetherWall.Core;

/// <summary>Everything that can stop a wallpaper from rendering on one monitor.</summary>
public readonly record struct PauseInputs(
    bool UserPaused,
    bool SessionLocked,
    bool DisplayOff,
    bool CoveredByFullscreenWindow,
    bool PauseOnFullscreenEnabled);

public static class PausePolicy
{
    public static bool ShouldPause(in PauseInputs i) =>
        i.UserPaused || i.SessionLocked || i.DisplayOff || (i.PauseOnFullscreenEnabled && i.CoveredByFullscreenWindow);

    /// <summary>A window hides the wallpaper of a monitor when it covers that monitor completely.</summary>
    public static bool CoversMonitor(RectI window, RectI monitor) => !monitor.IsEmpty && window.Contains(monitor);
}
