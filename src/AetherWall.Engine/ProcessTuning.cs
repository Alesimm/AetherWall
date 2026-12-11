using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

/// <summary>
/// Process-level resource hygiene for the background engine: below-normal priority,
/// Windows EcoQoS (efficiency cores / low power) and working-set trimming after heavy allocations.
/// </summary>
internal static unsafe class ProcessTuning
{
    private static bool? _ecoQoSEnabled;

    public static void ApplyBackgroundPriority()
    {
        Native.SetPriorityClass(Native.GetCurrentProcess(), Native.BELOW_NORMAL_PRIORITY_CLASS);
    }

    public static void SetEcoQoS(bool enabled)
    {
        if (_ecoQoSEnabled == enabled)
        {
            return;
        }

        _ecoQoSEnabled = enabled;
        var state = new Native.PROCESS_POWER_THROTTLING_STATE
        {
            Version = Native.PROCESS_POWER_THROTTLING_CURRENT_VERSION,
            ControlMask = Native.PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
            StateMask = enabled ? Native.PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0u,
        };
        Native.SetProcessInformation(Native.GetCurrentProcess(), Native.ProcessPowerThrottling,
            &state, (uint)sizeof(Native.PROCESS_POWER_THROTTLING_STATE));
    }

    public static void TrimMemory()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        Native.SetProcessWorkingSetSizeEx(Native.GetCurrentProcess(), -1, -1, 0);
    }
}
