using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using AetherWall.Core;
using AetherWall.Engine.Interop;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace AetherWall.Engine;

/// <summary>
/// Renderizador nativo de shaders HLSL (M7) sobre Direct3D 11 + DXGI flip-model.
/// Cero WebView2, cero copias por CPU, cero hooks globales: lee el cursor con GetCursorPos.
/// </summary>
internal sealed unsafe class ShaderRenderer : IWallpaperRenderer
{
    private const nuint RenderTimer = 201;
    private const nuint RecoveryTimer = 202;
    private const uint RecoveryDelayMs = 2000;
    private const int MaxRecoveries = 10;
    private const double StableSeconds = 60;

    /// <summary>uTime es un float: tras días encendido perdería precisión y el movimiento iría a saltos.</summary>
    internal const double TimeWrapSeconds = 6 * 3600;
    private const string FullscreenVertexShader = """
        struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
        VSOut main(uint id : SV_VertexID)
        {
            VSOut o;
            float2 uv = float2((id << 1) & 2, id & 2);
            o.uv = uv;
            o.pos = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
            return o;
        }
        """;

    private readonly nint _parentHwnd;
    private readonly string _path;
    private readonly string _name;
    private readonly RectI _bounds;
    private readonly int _width;
    private readonly int _height;
    private readonly uint _frameIntervalMs;
    private readonly Action<string?> _reportProblem;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private nint _childHwnd;
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGISwapChain1? _swapChain;
    private ID3D11RenderTargetView? _rtv;
    private ID3D11VertexShader? _vs;
    private ID3D11PixelShader? _ps;
    private ID3D11Buffer? _cbuffer;

    private double _elapsedSeconds;
    private double _lastTickSeconds;
    private double _readySinceSeconds;
    private float _smoothMouseX = 0.5f;
    private float _smoothMouseY = 0.5f;
    private bool _paused;
    private bool _deepSuspended;
    private bool _disposed;
    private bool _ready;
    private int _recoveries;

    public ShaderRenderer(
        nint parentHwnd,
        string path,
        RectI bounds,
        int targetFps,
        Action<string?> reportProblem)
    {
        _parentHwnd = parentHwnd;
        _path = path;
        _name = Path.GetFileName(path);
        _bounds = bounds;
        _width = Math.Max(1, bounds.Width);
        _height = Math.Max(1, bounds.Height);
        _frameIntervalMs = FrameInterval(targetFps);
        _reportProblem = reportProblem;

        InitializePipeline();
    }

    public bool IsAnimated => true;

    public bool HasPicture => _ready;

    /// <summary>
    /// Windows redondea los temporizadores a saltos de unos 15,6 ms: pedir 16 ms daba ~37 fps.
    /// Se pide un poco menos para caer en el salto correcto.
    /// </summary>
    internal static uint FrameInterval(int targetFps) => targetFps >= 45 ? 15u : 30u;

    /// <summary>Compila un archivo o código HLSL de pixel shader (ps_5_0, entrada <c>main</c>) y devuelve bytecode o error legible.</summary>
    internal static bool TryCompilePixelShader(string hlslSource, string sourceName, out byte[] bytecode, out string? error)
    {
        bytecode = [];
        error = null;
        return TryCompileShader(hlslSource, sourceName, "main", "ps_5_0", out bytecode, out error);
    }

    private static bool TryCompileShader(string source, string sourceName, string entryPoint, string target, out byte[] bytecode, out string? error)
    {
        bytecode = [];
        error = null;

        var srcBytes = Encoding.UTF8.GetBytes(source);
        var nameBytes = Encoding.UTF8.GetBytes(sourceName + '\0');
        var entryBytes = Encoding.ASCII.GetBytes(entryPoint + '\0');
        var targetBytes = Encoding.ASCII.GetBytes(target + '\0');

        nint codeBlob = 0;
        nint errBlob = 0;
        try
        {
            int hr;
            fixed (byte* srcPtr = srcBytes)
            fixed (byte* namePtr = nameBytes)
            fixed (byte* entryPtr = entryBytes)
            fixed (byte* targetPtr = targetBytes)
            {
                // D3DCOMPILE_OPTIMIZATION_LEVEL3 = 1 << 15
                hr = D3DCompile(
                    (nint)srcPtr,
                    (nuint)srcBytes.Length,
                    (nint)namePtr,
                    0,
                    0,
                    (nint)entryPtr,
                    (nint)targetPtr,
                    1u << 15,
                    0,
                    &codeBlob,
                    &errBlob);
            }

            if (hr < 0 || codeBlob == 0)
            {
                error = ReadBlobText(errBlob) ?? $"Error al compilar shader (0x{hr:X8}).";
                return false;
            }

            bytecode = ReadBlobBytes(codeBlob);
            return true;
        }
        catch (DllNotFoundException)
        {
            error = "Falta d3dcompiler_47.dll en el sistema.";
            return false;
        }
        finally
        {
            if (codeBlob != 0)
            {
                Marshal.Release(codeBlob);
            }

            if (errBlob != 0)
            {
                Marshal.Release(errBlob);
            }
        }
    }

    /// <summary>Dibuja un fotograma de un shader sin ventana y devuelve sus píxeles BGRA; null si no se puede.</summary>
    internal static byte[]? RenderStill(string hlslSource, int width, int height, float time)
    {
        if (!TryCompileShader(FullscreenVertexShader, "fullscreen_vs", "main", "vs_5_0", out var vsBytes, out _)
            || !TryCompilePixelShader(hlslSource, "miniatura.hlsl", out var psBytes, out _))
        {
            return null;
        }

        try
        {
            // WARP (por software) sirve de reserva si no hay GPU disponible.
            ID3D11Device? device = null;
            ID3D11DeviceContext? context = null;
            foreach (var driver in (DriverType[])[DriverType.Hardware, DriverType.Warp])
            {
                if (D3D11.D3D11CreateDevice(null, driver, DeviceCreationFlags.BgraSupport,
                    [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out device, out _, out context).Success)
                {
                    break;
                }
            }

            if (device is null || context is null)
            {
                return null;
            }

            using (device)
            using (context)
            {
                var description = new Texture2DDescription
                {
                    Width = (uint)width,
                    Height = (uint)height,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = Format.B8G8R8A8_UNorm,
                    SampleDescription = new SampleDescription(1, 0),
                    Usage = ResourceUsage.Default,
                    BindFlags = BindFlags.RenderTarget,
                };
                using var target = device.CreateTexture2D(description);
                description.Usage = ResourceUsage.Staging;
                description.BindFlags = BindFlags.None;
                description.CPUAccessFlags = CpuAccessFlags.Read;
                using var staging = device.CreateTexture2D(description);
                using var view = device.CreateRenderTargetView(target);
                using var vs = device.CreateVertexShader(vsBytes);
                using var ps = device.CreatePixelShader(psBytes);
                using var buffer = device.CreateBuffer(new BufferDescription(32, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));

                var mapped = context.Map(buffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
                *(ShaderParams*)mapped.DataPointer = new ShaderParams
                {
                    ResolutionX = width,
                    ResolutionY = height,
                    Time = time,
                    Delta = 0.016f,
                    MouseX = 0.62f,
                    MouseY = 0.42f,
                };
                context.Unmap(buffer, 0);

                context.OMSetRenderTargets(view);
                context.RSSetViewport(0, 0, width, height);
                context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
                context.VSSetShader(vs);
                context.PSSetShader(ps);
                context.PSSetConstantBuffer(0, buffer);
                context.Draw(3, 0);
                context.CopyResource(staging, target);

                var read = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                var pixels = new byte[width * height * 4];
                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(read.DataPointer + (nint)(y * read.RowPitch), pixels, y * width * 4, width * 4);
                }

                context.Unmap(staging, 0);
                return pixels;
            }
        }
        catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException or DllNotFoundException)
        {
            Log.Warn($"Cannot render a shader thumbnail: {ex.Message}");
            return null;
        }
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused || _disposed)
        {
            return;
        }

        _paused = paused;
        if (paused)
        {
            Native.KillTimer(_parentHwnd, RenderTimer);
        }
        else if (!_deepSuspended && _ready)
        {
            _lastTickSeconds = _clock.Elapsed.TotalSeconds;
            Native.SetTimer(_parentHwnd, RenderTimer, _frameIntervalMs, 0);
        }
    }

    public void SetDeepSuspended(bool suspended)
    {
        if (_deepSuspended == suspended || _disposed)
        {
            return;
        }

        _deepSuspended = suspended;
        if (suspended)
        {
            Native.KillTimer(_parentHwnd, RenderTimer);
            Native.KillTimer(_parentHwnd, RecoveryTimer);
            ReleasePipeline();
            Log.Info($"Shader '{_name}' deep-suspended (D3D11 pipeline released)");
        }
        else
        {
            InitializePipeline();
            Log.Info($"Shader '{_name}' resumed from deep suspend");
        }
    }

    public void SetMuted(bool muted)
    {
    }

    public void SetVolume(int volume)
    {
    }

    public nint? HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (message == Native.WM_TIMER && wParam == RenderTimer)
        {
            RenderFrame();
            return 0;
        }

        if (message == Native.WM_TIMER && wParam == RecoveryTimer)
        {
            Native.KillTimer(_parentHwnd, RecoveryTimer);
            if (!_deepSuspended)
            {
                InitializePipeline();
            }

            return 0;
        }

        if (message == Native.WM_ERASEBKGND)
        {
            return 1;
        }

        return null;
    }

    public void Dispose()
    {
        _disposed = true;
        Native.KillTimer(_parentHwnd, RenderTimer);
        Native.KillTimer(_parentHwnd, RecoveryTimer);
        ReleasePipeline();
        if (_childHwnd != 0 && Native.IsWindow(_childHwnd))
        {
            Native.DestroyWindow(_childHwnd);
        }

        _childHwnd = 0;
    }

    private void InitializePipeline()
    {
        if (_disposed)
        {
            return;
        }

        if (!File.Exists(_path))
        {
            _reportProblem($"No se encuentra el shader «{_name}».");
            return;
        }

        string source;
        try
        {
            source = File.ReadAllText(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _reportProblem($"No se pudo leer el shader «{_name}»: {ex.Message}");
            return;
        }

        if (!TryCompileShader(FullscreenVertexShader, "fullscreen_vs", "main", "vs_5_0", out var vsBytes, out var vsError))
        {
            _reportProblem($"Error interno compilando vertex shader: {vsError}");
            return;
        }

        if (!TryCompilePixelShader(source, _name, out var psBytes, out var psError))
        {
            Log.Warn($"Shader '{_name}' compile error: {psError}");
            var firstLine = (psError ?? "Error de sintaxis HLSL").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Error HLSL";
            _reportProblem($"Error en shader «{_name}»: {firstLine}");
            return;
        }

        if (_childHwnd == 0)
        {
            _childHwnd = Native.CreateWindowExW(
                Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE,
                WindowClass.Name,
                "AetherWall Shader",
                Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_DISABLED | Native.WS_CLIPSIBLINGS,
                0, 0, _width, _height,
                _parentHwnd, 0, Native.GetModuleHandleW(null), 0);
            if (_childHwnd == 0)
            {
                _reportProblem($"No se pudo crear la ventana de render para «{_name}».");
                return;
            }
        }

        try
        {
            D3D11.D3D11CreateDevice(
                null,
                DriverType.Hardware,
                DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0],
                out var device,
                out _,
                out var context).CheckError();
            _device = device;
            _context = context;

            using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
            using var adapter = dxgiDevice.GetAdapter();
            using var factory = adapter.GetParent<IDXGIFactory2>();

            var swapDesc = new SwapChainDescription1
            {
                Width = (uint)_width,
                Height = (uint)_height,
                Format = Format.B8G8R8A8_UNorm,
                Stereo = false,
                SampleDescription = new SampleDescription(1, 0),
                BufferUsage = Usage.RenderTargetOutput,
                BufferCount = 2,
                Scaling = Scaling.Stretch,
                SwapEffect = SwapEffect.FlipDiscard,
                AlphaMode = AlphaMode.Ignore,
            };
            _swapChain = factory.CreateSwapChainForHwnd(_device, _childHwnd, swapDesc);
            using (var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0))
            {
                _rtv = _device.CreateRenderTargetView(backBuffer);
            }

            _vs = _device.CreateVertexShader(vsBytes);
            _ps = _device.CreatePixelShader(psBytes);
            _cbuffer = _device.CreateBuffer(new BufferDescription(32, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));

            _ready = true;
            _reportProblem(null);
            _lastTickSeconds = _readySinceSeconds = _clock.Elapsed.TotalSeconds;
            RenderFrame();
            if (_ready && !_paused && !_deepSuspended)
            {
                Native.SetTimer(_parentHwnd, RenderTimer, _frameIntervalMs, 0);
            }

            Log.Info($"Shader ready: {_name} ({_width}x{_height}, timer {_frameIntervalMs} ms)");
        }
        catch (Exception ex)
        {
            Log.Error($"Shader init failed '{_name}'", ex);
            if (_recoveries == 0)
            {
                _reportProblem(GraphicsProblem);
            }

            // El controlador puede tardar en volver tras un reinicio o al iniciar sesión.
            Recover("init");
        }
    }

    /// <summary>La tarjeta gráfica se reinició o el controlador se actualizó: rehacer todo, sin insistir sin fin.</summary>
    private void Recover(string reason)
    {
        Native.KillTimer(_parentHwnd, RenderTimer);
        ReleasePipeline();
        if (_recoveries++ < MaxRecoveries)
        {
            Log.Warn($"Shader '{_name}' lost the graphics device ({reason}); rebuilding");
            Native.SetTimer(_parentHwnd, RecoveryTimer, RecoveryDelayMs, 0);
        }
        else
        {
            Log.Warn($"Shader '{_name}' could not recover the graphics device");
            _reportProblem(GraphicsProblem);
        }
    }

    private string GraphicsProblem => $"La tarjeta gráfica no responde y no se puede mostrar «{_name}». Vuelve a aplicarlo.";

    internal static double AdvanceTime(double elapsed, double delta) => (elapsed + delta) % TimeWrapSeconds;

    private void RenderFrame()
    {
        if (!_ready || _paused || _deepSuspended || _disposed
            || _context is null || _swapChain is null || _rtv is null || _vs is null || _ps is null || _cbuffer is null)
        {
            return;
        }

        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastTickSeconds, 0.0, 0.1);
        _lastTickSeconds = now;
        _elapsedSeconds = AdvanceTime(_elapsedSeconds, dt);
        if (_recoveries > 0 && now - _readySinceSeconds > StableSeconds)
        {
            _recoveries = 0; // lleva un rato bien: el próximo fallo vuelve a tener todos los intentos
        }

        if (Native.GetCursorPos(out var pt))
        {
            var nx = Math.Clamp((pt.X - _bounds.Left) / (float)_width, 0f, 1f);
            var ny = Math.Clamp((pt.Y - _bounds.Top) / (float)_height, 0f, 1f);
            // Suavizado ligero para un movimiento sedoso del ratón.
            var alpha = (float)Math.Clamp(dt * 8.0, 0.05, 1.0);
            _smoothMouseX += (nx - _smoothMouseX) * alpha;
            _smoothMouseY += (ny - _smoothMouseY) * alpha;
        }

        try
        {
            var mapped = _context.Map(_cbuffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
            var paramsData = new ShaderParams
            {
                ResolutionX = _width,
                ResolutionY = _height,
                Time = (float)_elapsedSeconds,
                Delta = (float)dt,
                MouseX = _smoothMouseX,
                MouseY = _smoothMouseY,
            };
            *(ShaderParams*)mapped.DataPointer = paramsData;
            _context.Unmap(_cbuffer, 0);

            _context.OMSetRenderTargets(_rtv);
            _context.RSSetViewport(0, 0, _width, _height);
            _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            _context.IASetInputLayout(null);
            _context.VSSetShader(_vs);
            _context.PSSetShader(_ps);
            _context.PSSetConstantBuffer(0, _cbuffer);
            _context.Draw(3, 0);
            var result = _swapChain.Present(1, PresentFlags.None);
            if (result.Failure)
            {
                Recover($"Present 0x{result.Code:X8}");
            }
        }
        catch (SharpGen.Runtime.SharpGenException ex)
        {
            Recover($"0x{ex.HResult:X8}");
        }
    }

    private void ReleasePipeline()
    {
        _ready = false;
        _cbuffer?.Dispose();
        _cbuffer = null;
        _ps?.Dispose();
        _ps = null;
        _vs?.Dispose();
        _vs = null;
        _rtv?.Dispose();
        _rtv = null;
        _swapChain?.Dispose();
        _swapChain = null;
        _context?.Dispose();
        _context = null;
        _device?.Dispose();
        _device = null;
    }

    private static byte[] ReadBlobBytes(nint blob)
    {
        // ID3DBlob vtable: GetBufferPointer = slot 3, GetBufferSize = slot 4.
        var vtable = *(void***)blob;
        var getPtr = (delegate* unmanaged[Stdcall]<nint, nint>)vtable[3];
        var getSize = (delegate* unmanaged[Stdcall]<nint, nuint>)vtable[4];
        var ptr = getPtr(blob);
        var size = (int)getSize(blob);
        var bytes = new byte[size];
        Marshal.Copy(ptr, bytes, 0, size);
        return bytes;
    }

    private static string? ReadBlobText(nint blob)
    {
        if (blob == 0)
        {
            return null;
        }

        var bytes = ReadBlobBytes(blob);
        return Encoding.UTF8.GetString(bytes).Trim();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShaderParams
    {
        public float ResolutionX;
        public float ResolutionY;
        public float Time;
        public float Delta;
        public float MouseX;
        public float MouseY;
        public float Pad0;
        public float Pad1;
    }

    [DllImport("d3dcompiler_47.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int D3DCompile(
        nint pSrcData,
        nuint srcDataSize,
        nint pSourceName,
        nint pDefines,
        nint pInclude,
        nint pEntrypoint,
        nint pTarget,
        uint flags1,
        uint flags2,
        nint* ppCode,
        nint* ppErrorMsgs);
}
