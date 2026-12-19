using AetherWall.Engine;

namespace AetherWall.Engine.Host;

internal static class Program
{
    [STAThread]
    private static int Main() => EngineHost.Run();
}
