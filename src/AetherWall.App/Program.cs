using System.Runtime.InteropServices;
using AetherWall.Engine;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;

namespace AetherWall.App;

public static class Program
{
    private static readonly string AppMutexName = @"Local\AetherWall.App.Running" + AetherWall.Core.AppPaths.InstanceSuffix;

    [STAThread]
    private static int Main(string[] args)
    {
        // Velopack lifecycle hooks (install, update, uninstall). Must run before any other logic;
        // exits immediately when invoked with --veloapp-* flags and returns in <1 ms otherwise.
        VelopackApp.Build()
            .SetArgs(args)
            .OnBeforeUpdateFastCallback(_ => UpdateService.StopEngineBestEffort())
            .OnAfterUpdateFastCallback(_ =>
            {
                if (Environment.ProcessPath is { } exe && AetherWall.Core.AppPaths.InstanceSuffix.Length == 0)
                {
                    Autostart.Default.RepairPath(exe);
                }
            })
            .OnBeforeUninstallFastCallback(_ =>
            {
                UpdateService.StopEngineBestEffort();
                Autostart.Default.Disable();
            })
            .Run();

        // Engine mode: no XAML, no window, just the wallpapers and the tray icon.
        if (args.Contains(EngineHost.CommandLineSwitch, StringComparer.OrdinalIgnoreCase))
        {
            return EngineHost.Run();
        }

        // Isolated WebView2 host mode: one child process per web wallpaper (ADR-0004).
        if (args.Contains(WebHostRunner.CommandLineSwitch, StringComparer.OrdinalIgnoreCase))
        {
            return WebHostRunner.Run(args);
        }

        using var mutex = new Mutex(initiallyOwned: true, AppMutexName, out var isFirst);
        if (!isFirst)
        {
            BringExistingWindowToFront();
            return 0;
        }

        Log.Init("app");
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(static _ =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            var app = new App();
            GC.KeepAlive(app);
        });
        return 0;
    }

    private static void BringExistingWindowToFront()
    {
        // Con la clase de ventana: una carpeta llamada «AetherWall» no cuenta.
        var hwnd = FindWindowW("WinUIDesktopWin32WindowClass", MainWindow.WindowTitle);
        if (hwnd != 0)
        {
            ShowWindow(hwnd, 9 /* SW_RESTORE */);
            SetForegroundWindow(hwnd);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);
}
