namespace AetherWall.Engine;

/// <summary>Entry point of the engine process (the same executable as the app, started with --engine).</summary>
public static class EngineHost
{
    public const string CommandLineSwitch = "--engine";
    public const string NativeExeName = "AetherWallEngine.exe";
    private static readonly string MutexName = @"Local\AetherWall.Engine.Running" + AetherWall.Core.AppPaths.InstanceSuffix;

    /// <summary>Devuelve la ruta de AetherWall.exe (para abrir la app o --webhost) incluso si corre el motor NativeAOT.</summary>
    public static string? ResolveAppExecutable()
    {
        var sibling = Path.Combine(AppContext.BaseDirectory, "AetherWall.exe");
        return File.Exists(sibling) ? sibling : Environment.ProcessPath;
    }

    /// <summary>Runs the engine until it has nothing to show or the user exits. One instance per session.</summary>
    public static int Run()
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var isFirst);
        if (!isFirst)
        {
            return 0;
        }

        Log.Init("engine");
        Log.Info($"Engine started (pid {Environment.ProcessId})");
        try
        {
            new EngineApp().Run();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("Engine crashed", ex);
            return 1;
        }
    }

    public static bool IsRunning()
    {
        if (Mutex.TryOpenExisting(MutexName, out var mutex))
        {
            mutex.Dispose();
            return true;
        }

        return false;
    }
}
