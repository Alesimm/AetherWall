using System.Runtime.InteropServices;
using AetherWall.Engine.Interop;

namespace AetherWall.Engine;

internal enum TrayCommand
{
    None = 0,
    OpenApp = 1,
    TogglePause = 2,
    Exit = 3,
    NextWallpaper = 4,
    ToggleMute = 5,
}

/// <summary>Notification-area icon: the only UI the engine has.</summary>
internal sealed class TrayIcon : IDisposable
{
    public const uint CallbackMessage = Native.WM_APP + 1;
    private readonly nint _hwnd;
    private readonly nint _icon;
    private readonly bool _ownsIcon;

    public TrayIcon(nint hwnd)
    {
        _hwnd = hwnd;
        var trayIcoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AetherWallTray.ico");
        if (File.Exists(trayIcoPath))
        {
            var custom = Native.LoadImageW(0, trayIcoPath, Native.IMAGE_ICON,
                Native.GetSystemMetrics(Native.SM_CXSMICON), Native.GetSystemMetrics(Native.SM_CYSMICON), Native.LR_LOADFROMFILE);
            if (custom != 0)
            {
                _icon = custom;
                _ownsIcon = true;
            }
        }

        if (_icon == 0)
        {
            if (Environment.ProcessPath is { } exe && Native.ExtractIconExW(exe, 0, out var large, out var small, 1) > 0 && small != 0)
            {
                _icon = small;
                _ownsIcon = true;
                if (large != 0)
                {
                    Native.DestroyIcon(large);
                }
            }
            else
            {
                _icon = Native.LoadIconW(0, 32512 /* IDI_APPLICATION */);
            }
        }

        Show();
    }

    /// <summary>(Re)adds the icon. Needed again when Explorer restarts.</summary>
    public void Show()
    {
        var data = CreateData();
        data.uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        data.szTip = "AetherWall";
        if (!Native.Shell_NotifyIconW(Native.NIM_ADD, data))
        {
            Native.Shell_NotifyIconW(Native.NIM_MODIFY, data);
        }
    }

    public TrayCommand ShowMenu(bool paused, bool muted)
    {
        var menu = Native.CreatePopupMenu();
        try
        {
            Native.AppendMenuW(menu, Native.MF_STRING, (nuint)TrayCommand.OpenApp, "Abrir AetherWall");
            Native.AppendMenuW(menu, Native.MF_STRING, (nuint)TrayCommand.TogglePause, paused ? "Reanudar fondos" : "Pausar fondos");
            Native.AppendMenuW(menu, Native.MF_STRING, (nuint)TrayCommand.NextWallpaper, "Siguiente fondo");
            Native.AppendMenuW(menu, Native.MF_STRING, (nuint)TrayCommand.ToggleMute, muted ? "Activar sonido" : "Silenciar");
            Native.AppendMenuW(menu, Native.MF_SEPARATOR, 0, null);
            Native.AppendMenuW(menu, Native.MF_STRING, (nuint)TrayCommand.Exit, "Salir");

            Native.GetCursorPos(out var point);
            Native.SetForegroundWindow(_hwnd); // required so the menu closes when the user clicks elsewhere
            var command = Native.TrackPopupMenu(menu, Native.TPM_RIGHTBUTTON | Native.TPM_RETURNCMD | Native.TPM_NONOTIFY,
                point.X, point.Y, 0, _hwnd, 0);
            Native.PostMessageW(_hwnd, Native.WM_NULL, 0, 0);
            return (TrayCommand)command;
        }
        finally
        {
            Native.DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        Native.Shell_NotifyIconW(Native.NIM_DELETE, CreateData());
        if (_ownsIcon)
        {
            Native.DestroyIcon(_icon);
        }
    }

    private Native.NOTIFYICONDATAW CreateData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = 1,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };
}
