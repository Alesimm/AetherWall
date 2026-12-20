using System.Runtime.InteropServices;
using AetherWall.Core;

namespace AetherWall.Engine;

/// <summary>
/// Ajusta la transparencia de la barra de tareas de Windows en todos los monitores
/// usando SetWindowCompositionAttribute (sin inyección, sin hooks, sin privilegios de administrador).
/// </summary>
public static class TaskbarStyleController
{
    private const int WcaAccentPolicy = 19;
    private const int AccentDisabled = 0;
    private const int AccentEnableTransparentGradient = 2;
    private const int AccentEnableBlurBehind = 3;

    /// <summary>Aplica el modo seleccionado a la barra principal y a las barras de monitores secundarios.</summary>
    public static int Apply(TaskbarMode mode)
    {
        var policy = mode switch
        {
            TaskbarMode.Transparent => new AccentPolicy
            {
                AccentState = AccentEnableTransparentGradient,
                AccentFlags = 2,
                GradientColor = 0x00000000u,
            },
            TaskbarMode.Blur => new AccentPolicy
            {
                AccentState = AccentEnableBlurBehind,
                AccentFlags = 2,
                GradientColor = 0x33000000u,
            },
            _ => new AccentPolicy
            {
                AccentState = AccentDisabled,
                AccentFlags = 0,
                GradientColor = 0x00000000u,
            },
        };

        var updated = 0;
        var primary = FindWindowW("Shell_TrayWnd", null);
        if (primary != 0 && ApplyToWindow(primary, ref policy))
        {
            updated++;
        }

        nint secondary = 0;
        while ((secondary = FindWindowExW(0, secondary, "Shell_SecondaryTrayWnd", null)) != 0)
        {
            if (ApplyToWindow(secondary, ref policy))
            {
                updated++;
            }
        }

        return updated;
    }

    /// <summary>Restaura la barra de tareas a su apariencia normal de Windows.</summary>
    public static void Restore() => Apply(TaskbarMode.Default);

    private static unsafe bool ApplyToWindow(nint hwnd, ref AccentPolicy policy)
    {
        var size = Marshal.SizeOf<AccentPolicy>();
        fixed (AccentPolicy* policyPtr = &policy)
        {
            var data = new WindowCompositionAttribData
            {
                Attribute = WcaAccentPolicy,
                Data = (nint)policyPtr,
                SizeOfData = size,
            };
            return SetWindowCompositionAttribute(hwnd, ref data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttribData
    {
        public int Attribute;
        public nint Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowExW(nint parent, nint childAfter, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool SetWindowCompositionAttribute(nint hwnd, ref WindowCompositionAttribData data);
}
