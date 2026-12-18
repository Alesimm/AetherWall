namespace AetherWall.Core;

public enum MonitorPowerState
{
    Running,
    Paused,
    DeepSuspended,
}

/// <summary>
/// Tracks how long a monitor has remained paused so the engine can transition to
/// <see cref="MonitorPowerState.DeepSuspended"/> and release heavy decoders/GPU caches.
/// Deterministic with an injectable clock so it can be tested without real timers.
/// </summary>
public sealed class DeepSuspendTracker
{
    private TimeSpan? _pausedSince;
    private TimeSpan? _pauseWantedSince;

    public MonitorPowerState State { get; private set; } = MonitorPowerState.Running;

    /// <summary>
    /// Advances the state. <paramref name="pauseDelay"/> is a debounce: a running monitor only pauses once the
    /// request to pause has been steady for that long, so the quick pause/resume flapping that Windows produces
    /// while windows minimise or restore never reaches the player (no flicker). Resuming is always immediate.
    /// </summary>
    public MonitorPowerState Update(bool shouldPause, TimeSpan now, TimeSpan deepSuspendAfter, TimeSpan pauseDelay = default)
    {
        if (!shouldPause)
        {
            _pausedSince = null;
            _pauseWantedSince = null;
            State = MonitorPowerState.Running;
            return State;
        }

        if (State == MonitorPowerState.Running && pauseDelay > TimeSpan.Zero)
        {
            _pauseWantedSince ??= now;
            if (now - _pauseWantedSince.Value < pauseDelay)
            {
                return State;
            }
        }

        _pausedSince ??= now;
        if (deepSuspendAfter < TimeSpan.Zero)
        {
            State = MonitorPowerState.Paused;
        }
        else if (deepSuspendAfter == TimeSpan.Zero || now - _pausedSince.Value >= deepSuspendAfter)
        {
            State = MonitorPowerState.DeepSuspended;
        }
        else
        {
            State = MonitorPowerState.Paused;
        }

        return State;
    }

    public void Reset()
    {
        _pausedSince = null;
        _pauseWantedSince = null;
        State = MonitorPowerState.Running;
    }
}

/// <summary>Everything that can stop a wallpaper from rendering on one monitor.</summary>
public readonly record struct PauseInputs(
    bool UserPaused,
    bool SessionLocked,
    bool DisplayOff,
    bool HiddenByWindows);

public static class PausePolicy
{
    /// <summary>
    /// Share of the work area that may stay uncovered and still count as hidden: the thin gaps between
    /// snapped windows and the rounded corners of Windows 11 are not a visible wallpaper.
    /// </summary>
    public const double VisibleTolerance = 0.01;

    public static bool ShouldPause(in PauseInputs i) =>
        i.UserPaused || i.SessionLocked || i.DisplayOff || i.HiddenByWindows;

    /// <summary>A window hides the wallpaper of a monitor when it covers that monitor completely.</summary>
    public static bool CoversMonitor(RectI window, RectI monitor) => !monitor.IsEmpty && window.Contains(monitor);

    /// <summary>
    /// Whether the wallpaper of one monitor is out of sight.
    /// </summary>
    /// <param name="monitor">The whole monitor.</param>
    /// <param name="workArea">The monitor without the taskbar.</param>
    /// <param name="opaqueWindows">Bounds of every visible, opaque top-level window, in any order.</param>
    /// <param name="mode">What the user wants to count as hidden.</param>
    public static bool IsHidden(RectI monitor, RectI workArea, IReadOnlyList<RectI> opaqueWindows, PauseMode mode)
    {
        if (mode == PauseMode.Never || monitor.IsEmpty)
        {
            return false;
        }

        foreach (var window in opaqueWindows)
        {
            if (CoversMonitor(window, monitor))
            {
                return true;
            }
        }

        if (mode != PauseMode.Covered || workArea.IsEmpty)
        {
            return false;
        }

        return UncoveredArea(workArea, opaqueWindows) <= workArea.Area * VisibleTolerance;
    }

    /// <summary>Area of <paramref name="region"/> that none of the windows covers.</summary>
    public static long UncoveredArea(RectI region, IReadOnlyList<RectI> windows)
    {
        var free = new List<RectI> { region };
        var next = new List<RectI>();
        foreach (var window in windows)
        {
            if (window.Intersect(region).IsEmpty)
            {
                continue;
            }

            next.Clear();
            foreach (var piece in free)
            {
                Subtract(piece, window, next);
            }

            (free, next) = (next, free);
            if (free.Count == 0)
            {
                return 0;
            }
        }

        long area = 0;
        foreach (var piece in free)
        {
            area += piece.Area;
        }

        return area;
    }

    /// <summary>Adds to <paramref name="result"/> the up to four rectangles of <paramref name="piece"/> left outside <paramref name="hole"/>.</summary>
    private static void Subtract(RectI piece, RectI hole, List<RectI> result)
    {
        var overlap = piece.Intersect(hole);
        if (overlap.IsEmpty)
        {
            result.Add(piece);
            return;
        }

        if (overlap.Top > piece.Top)
        {
            result.Add(new RectI(piece.Left, piece.Top, piece.Right, overlap.Top));
        }

        if (overlap.Bottom < piece.Bottom)
        {
            result.Add(new RectI(piece.Left, overlap.Bottom, piece.Right, piece.Bottom));
        }

        if (overlap.Left > piece.Left)
        {
            result.Add(new RectI(piece.Left, overlap.Top, overlap.Left, overlap.Bottom));
        }

        if (overlap.Right < piece.Right)
        {
            result.Add(new RectI(overlap.Right, overlap.Top, piece.Right, overlap.Bottom));
        }
    }
}
