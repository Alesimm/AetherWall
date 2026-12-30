using AetherWall.Core;
using AetherWall.Engine.Interop;
using Microsoft.Win32;
using Windows.Foundation.Collections;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Xunit;

namespace AetherWall.Engine.Tests;

/// <summary>A pixel as the engine stores it: premultiplied BGRA.</summary>
internal readonly record struct Bgra(byte B, byte G, byte R, byte A)
{
    public static readonly Bgra Red = new(0, 0, 255, 255);
    public static readonly Bgra Green = new(0, 255, 0, 255);
    public static readonly Bgra Blue = new(255, 0, 0, 255);
    public static readonly Bgra White = new(255, 255, 255, 255);
    public static readonly Bgra Clear = new(0, 0, 0, 0);

    public static Bgra At(byte[] pixels, int width, int x, int y)
    {
        var i = ((y * width) + x) * 4;
        return new Bgra(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
    }

    /// <summary>Same colour within what a lossy codec or a resampling filter may change.</summary>
    public bool IsNear(Bgra other, int tolerance = 40) =>
        Math.Abs(B - other.B) <= tolerance && Math.Abs(G - other.G) <= tolerance
        && Math.Abs(R - other.R) <= tolerance && Math.Abs(A - other.A) <= tolerance;
}

/// <summary>Builds small image files with Windows' own encoders, so the tests carry no binary fixtures.</summary>
internal static class Fixtures
{
    public static byte[] Solid(int width, int height, Func<int, int, Bgra> colour)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var c = colour(x, y);
                var i = ((y * width) + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (c.B, c.G, c.R, c.A);
            }
        }

        return pixels;
    }

    public static async Task WriteAsync(string path, Guid encoderId, int width, int height, byte[] pixels, ushort? exifOrientation = null)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(encoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)width, (uint)height, 96, 96, pixels);
        if (exifOrientation is { } orientation)
        {
            await encoder.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet
            {
                ["System.Photo.Orientation"] = new BitmapTypedValue(orientation, Windows.Foundation.PropertyType.UInt16),
            });
        }

        await encoder.FlushAsync();
        await SaveAsync(stream, path);
    }

    /// <summary>Writes a GIF. Each frame is a patch: its own size, position, delay (1/100 s) and disposal rule.</summary>
    public static async Task WriteGifAsync(string path, params (int Left, int Top, int Width, int Height, Bgra Colour, ushort Delay, byte Disposal)[] frames)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.GifEncoderId, stream);
        for (var i = 0; i < frames.Length; i++)
        {
            var f = frames[i];
            if (i > 0)
            {
                await encoder.GoToNextFrameAsync();
            }

            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)f.Width, (uint)f.Height, 96, 96,
                Solid(f.Width, f.Height, (_, _) => f.Colour));
            await encoder.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet
            {
                ["/imgdesc/Left"] = new BitmapTypedValue((ushort)f.Left, Windows.Foundation.PropertyType.UInt16),
                ["/imgdesc/Top"] = new BitmapTypedValue((ushort)f.Top, Windows.Foundation.PropertyType.UInt16),
                ["/grctlext/Delay"] = new BitmapTypedValue(f.Delay, Windows.Foundation.PropertyType.UInt16),
                ["/grctlext/Disposal"] = new BitmapTypedValue(f.Disposal, Windows.Foundation.PropertyType.UInt8),
            });
        }

        await encoder.FlushAsync();
        await SaveAsync(stream, path);
    }

    private static async Task SaveAsync(InMemoryRandomAccessStream stream, string path)
    {
        stream.Seek(0);
        var bytes = new byte[stream.Size];
        using var reader = new DataReader(stream);
        await reader.LoadAsync((uint)stream.Size);
        reader.ReadBytes(bytes);
        await File.WriteAllBytesAsync(path, bytes);
    }
}

public abstract class TempFolderTests : IDisposable
{
    protected string Dir { get; } = Path.Combine(Path.GetTempPath(), "aetherwall-engine-tests-" + Guid.NewGuid().ToString("N"));

    protected TempFolderTests() => Directory.CreateDirectory(Dir);

    public void Dispose()
    {
        Directory.Delete(Dir, recursive: true);
        GC.SuppressFinalize(this);
    }
}

public sealed class StillImageTests : TempFolderTests
{
    /// <summary>400x200: left half red, right half blue.</summary>
    private async Task<string> TwoHalvesAsync()
    {
        var path = Path.Combine(Dir, "halves.png");
        await Fixtures.WriteAsync(path, BitmapEncoder.PngEncoderId, 400, 200, Fixtures.Solid(400, 200, (x, _) => x < 200 ? Bgra.Red : Bgra.Blue));
        return path;
    }

    [Fact]
    public async Task Fill_covers_the_target_and_crops_the_sides()
    {
        var pixels = await StillImage.DecodeAsync(await TwoHalvesAsync(), 100, 100, FitMode.Fill);

        Assert.Equal(100 * 100 * 4, pixels.Length);
        Assert.Equal(Bgra.Red, Bgra.At(pixels, 100, 10, 50));
        Assert.Equal(Bgra.Blue, Bgra.At(pixels, 100, 90, 50));
        Assert.Equal(Bgra.Red, Bgra.At(pixels, 100, 10, 0));
        Assert.Equal(Bgra.Blue, Bgra.At(pixels, 100, 90, 99));
    }

    [Fact]
    public async Task Fit_shows_everything_between_transparent_bars()
    {
        var pixels = await StillImage.DecodeAsync(await TwoHalvesAsync(), 100, 100, FitMode.Fit);

        Assert.Equal(Bgra.Clear, Bgra.At(pixels, 100, 50, 10));  // bar above
        Assert.Equal(Bgra.Clear, Bgra.At(pixels, 100, 50, 90));  // bar below
        Assert.Equal(Bgra.Red, Bgra.At(pixels, 100, 5, 50));     // the picture is 100x50, rows 25..74
        Assert.Equal(Bgra.Blue, Bgra.At(pixels, 100, 95, 50));
        Assert.Equal(Bgra.Red, Bgra.At(pixels, 100, 5, 26));
        Assert.Equal(Bgra.Blue, Bgra.At(pixels, 100, 95, 73));
    }

    [Fact]
    public async Task Stretch_uses_the_whole_target()
    {
        var pixels = await StillImage.DecodeAsync(await TwoHalvesAsync(), 100, 100, FitMode.Stretch);

        Assert.Equal(Bgra.Red, Bgra.At(pixels, 100, 10, 2));
        Assert.Equal(Bgra.Blue, Bgra.At(pixels, 100, 90, 97));
    }

    [Fact]
    public async Task Center_keeps_the_original_size()
    {
        var path = await TwoHalvesAsync();

        // Smaller than the target: surrounded by transparent pixels.
        var small = await StillImage.DecodeAsync(path, 600, 400, FitMode.Center);
        Assert.Equal(Bgra.Clear, Bgra.At(small, 600, 99, 200));
        Assert.Equal(Bgra.Red, Bgra.At(small, 600, 100, 100));
        Assert.Equal(Bgra.Blue, Bgra.At(small, 600, 499, 299));
        Assert.Equal(Bgra.Clear, Bgra.At(small, 600, 500, 200));
        Assert.Equal(Bgra.Clear, Bgra.At(small, 600, 300, 99));

        // Larger than the target: the middle of the picture, unscaled, so the red/blue edge stays in the middle.
        var large = await StillImage.DecodeAsync(path, 100, 100, FitMode.Center);
        Assert.Equal(Bgra.Red, Bgra.At(large, 100, 49, 50));
        Assert.Equal(Bgra.Blue, Bgra.At(large, 100, 50, 50));
    }

    [Fact]
    public async Task Enlarging_a_small_picture_fills_the_target()
    {
        var path = Path.Combine(Dir, "tiny.png");
        await Fixtures.WriteAsync(path, BitmapEncoder.PngEncoderId, 4, 2, Fixtures.Solid(4, 2, (x, _) => x < 2 ? Bgra.Green : Bgra.White));

        var pixels = await StillImage.DecodeAsync(path, 200, 100, FitMode.Fill);
        Assert.True(Bgra.At(pixels, 200, 20, 50).IsNear(Bgra.Green));
        Assert.True(Bgra.At(pixels, 200, 180, 50).IsNear(Bgra.White));
    }

    [Theory]
    [InlineData(FitMode.Fill, 30, 60)]   // same shape as the rotated picture
    [InlineData(FitMode.Fill, 90, 180)]  // enlarged
    [InlineData(FitMode.Stretch, 60, 60)]
    public async Task Photos_taken_sideways_are_turned_upright(FitMode fit, int width, int height)
    {
        // Stored 60x30 with "rotate 90 degrees clockwise to view": the user sees 30x60.
        // Stored left half red, right half blue => seen: top half red, bottom half blue.
        var path = Path.Combine(Dir, "sideways.jpg");
        await Fixtures.WriteAsync(path, BitmapEncoder.JpegEncoderId, 60, 30,
            Fixtures.Solid(60, 30, (x, _) => x < 30 ? Bgra.Red : Bgra.Blue), exifOrientation: 6);

        var pixels = await StillImage.DecodeAsync(path, width, height, fit);

        Assert.Equal(width * height * 4, pixels.Length);
        Assert.True(Bgra.At(pixels, width, width / 2, height / 6).IsNear(Bgra.Red), "top should be red");
        Assert.True(Bgra.At(pixels, width, width / 2, height * 5 / 6).IsNear(Bgra.Blue), "bottom should be blue");
        Assert.True(Bgra.At(pixels, width, 2, height / 6).IsNear(Bgra.Red), "top-left should be red");
        Assert.True(Bgra.At(pixels, width, width - 3, height * 5 / 6).IsNear(Bgra.Blue), "bottom-right should be blue");
    }

    [Fact]
    public async Task A_file_that_is_not_an_image_fails_instead_of_showing_garbage()
    {
        var path = Path.Combine(Dir, "fake.png");
        await File.WriteAllTextAsync(path, "this is not a picture", TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<Exception>(() => StillImage.DecodeAsync(path, 10, 10, FitMode.Fill));
    }
}

public sealed class AnimatedImageTests : TempFolderTests
{
    private static async Task<(AnimatedImage? Animation, IDisposable Keep)> OpenAsync(string path)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var decoder = await BitmapDecoder.CreateAsync(file.AsRandomAccessStream());
        return (await AnimatedImage.TryCreateAsync(decoder), file);
    }

    [Fact]
    public async Task Frames_are_patches_drawn_over_the_previous_ones()
    {
        // 8x8 red; then a 4x4 green patch in the middle that must be erased afterwards; then a 2x2 blue corner.
        var path = Path.Combine(Dir, "patches.gif");
        await Fixtures.WriteGifAsync(path,
            (0, 0, 8, 8, Bgra.Red, 5, 1),
            (2, 2, 4, 4, Bgra.Green, 20, 2),
            (0, 0, 2, 2, Bgra.Blue, 0, 0));

        var (animation, keep) = await OpenAsync(path);
        using (keep)
        {
            Assert.NotNull(animation);
            Assert.Equal((8, 8, 3), (animation.Width, animation.Height, animation.FrameCount));

            Assert.Equal(TimeSpan.FromMilliseconds(50), await animation.RenderNextAsync());
            Assert.Equal(Bgra.Red, Bgra.At(animation.Canvas, 8, 0, 0));
            Assert.Equal(Bgra.Red, Bgra.At(animation.Canvas, 8, 4, 4));

            Assert.Equal(TimeSpan.FromMilliseconds(200), await animation.RenderNextAsync());
            Assert.Equal(Bgra.Green, Bgra.At(animation.Canvas, 8, 2, 2));
            Assert.Equal(Bgra.Green, Bgra.At(animation.Canvas, 8, 5, 5));
            Assert.Equal(Bgra.Red, Bgra.At(animation.Canvas, 8, 1, 1));   // outside the patch: untouched
            Assert.Equal(Bgra.Red, Bgra.At(animation.Canvas, 8, 6, 6));

            // No delay stored: plays at the 10 fps browsers use.
            Assert.Equal(TimeSpan.FromMilliseconds(100), await animation.RenderNextAsync());
            Assert.Equal(Bgra.Blue, Bgra.At(animation.Canvas, 8, 0, 0));
            Assert.Equal(Bgra.Blue, Bgra.At(animation.Canvas, 8, 1, 1));
            Assert.Equal(Bgra.Clear, Bgra.At(animation.Canvas, 8, 2, 2)); // the green patch asked to be erased
            Assert.Equal(Bgra.Clear, Bgra.At(animation.Canvas, 8, 5, 5));
            Assert.Equal(Bgra.Red, Bgra.At(animation.Canvas, 8, 7, 7));

            // The loop starts again from an empty picture.
            Assert.Equal(0, animation.NextIndex);
            await animation.RenderNextAsync();
            Assert.Equal(Bgra.Red, Bgra.At(animation.Canvas, 8, 0, 0));
            Assert.Equal(Bgra.Red, Bgra.At(animation.Canvas, 8, 4, 4));
        }
    }

    [Fact]
    public async Task A_frame_can_ask_to_be_undone()
    {
        // Disposal 3 = "put back what was there before me".
        var path = Path.Combine(Dir, "undo.gif");
        await Fixtures.WriteGifAsync(path,
            (0, 0, 6, 6, Bgra.Red, 10, 1),
            (1, 1, 3, 3, Bgra.Green, 10, 3),
            (4, 4, 2, 2, Bgra.Blue, 10, 1));

        var (animation, keep) = await OpenAsync(path);
        using (keep)
        {
            Assert.NotNull(animation);
            await animation.RenderNextAsync();
            await animation.RenderNextAsync();
            Assert.Equal(Bgra.Green, Bgra.At(animation.Canvas, 6, 2, 2));

            await animation.RenderNextAsync();
            Assert.Equal(Bgra.Red, Bgra.At(animation.Canvas, 6, 2, 2)); // green undone
            Assert.Equal(Bgra.Blue, Bgra.At(animation.Canvas, 6, 5, 5));
        }
    }

    [Fact]
    public async Task A_gif_with_a_single_frame_is_a_still()
    {
        var path = Path.Combine(Dir, "single.gif");
        await Fixtures.WriteGifAsync(path, (0, 0, 8, 8, Bgra.Red, 10, 0));

        var (animation, keep) = await OpenAsync(path);
        using (keep)
        {
            Assert.Null(animation);
        }
    }

    [Fact]
    public async Task Other_formats_are_never_treated_as_animations()
    {
        var path = Path.Combine(Dir, "plain.png");
        await Fixtures.WriteAsync(path, BitmapEncoder.PngEncoderId, 8, 8, Fixtures.Solid(8, 8, (_, _) => Bgra.Red));

        var (animation, keep) = await OpenAsync(path);
        using (keep)
        {
            Assert.Null(animation);
        }
    }
}

public sealed class AutostartTests : IDisposable
{
    private const string Exe = @"C:\Apps\AetherWall\AetherWall.exe";
    private readonly string _root = @"Software\AetherWall.Tests\" + Guid.NewGuid().ToString("N");
    private readonly Autostart _autostart;

    // A scratch key: the tests never touch the real "start with Windows" list.
    public AutostartTests() => _autostart = new Autostart(_root + @"\Run", _root + @"\Approved", "AetherWall");

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\AetherWall.Tests", writable: true);
        if (parent is { SubKeyCount: 0, ValueCount: 0 })
        {
            Registry.CurrentUser.DeleteSubKey(@"Software\AetherWall.Tests", throwOnMissingSubKey: false);
        }
    }

    private string? RunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_root + @"\Run");
        return key?.GetValue("AetherWall") as string;
    }

    [Fact]
    public void Is_off_until_enabled()
    {
        Assert.False(_autostart.IsEnabled());
        Assert.False(_autostart.RepairPath(Exe));
        _autostart.Disable(); // turning off what is already off is fine
    }

    [Fact]
    public void Enabling_starts_the_engine_not_the_window()
    {
        _autostart.Enable(Exe);

        Assert.True(_autostart.IsEnabled());
        Assert.Equal("\"" + Exe + "\" --engine", RunValue());
    }

    [Fact]
    public void Disabling_removes_the_entry()
    {
        _autostart.Enable(Exe);
        _autostart.Disable();

        Assert.False(_autostart.IsEnabled());
        Assert.Null(RunValue());
    }

    [Fact]
    public void Respects_task_manager_and_enabling_again_overrides_it()
    {
        _autostart.Enable(Exe);
        using (var approved = Registry.CurrentUser.CreateSubKey(_root + @"\Approved"))
        {
            // What Task Manager writes when the user disables a startup app there.
            approved.SetValue("AetherWall", new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        }

        Assert.False(_autostart.IsEnabled());

        _autostart.Enable(Exe);
        Assert.True(_autostart.IsEnabled());
    }

    [Fact]
    public void A_moved_portable_exe_is_followed()
    {
        _autostart.Enable(@"C:\Old\AetherWall.exe");

        Assert.True(_autostart.RepairPath(Exe));
        Assert.Equal(Autostart.CommandFor(Exe), RunValue());
        Assert.False(_autostart.RepairPath(Exe)); // already right
        Assert.True(_autostart.IsEnabled());
    }
}

[Collection("Ventanas del motor")]
public sealed class WindowFinderTests
{
    [Fact]
    public void Finds_a_window_after_it_becomes_a_child()
    {
        var title = "AetherWall.Test." + Guid.NewGuid().ToString("N");
        var parent = WindowClass.Create(title + ".parent", 0, 0x80000000, 0, 0, 10, 10, (_, _, _, _) => null);
        var child = WindowClass.Create(title, 0, 0x80000000, 0, 0, 10, 10, (_, _, _, _) => null);
        try
        {
            Assert.Equal(child, WindowFinder.FindByTitle(title));
            Interop.Native.SetWindowLongPtr(child, Interop.Native.GWL_STYLE, unchecked((nint)Interop.Native.WS_CHILD));
            Interop.Native.SetParent(child, parent);

            Assert.Equal(0, Interop.Native.FindWindowW(null, title));
            Assert.Equal(child, WindowFinder.FindByTitle(title));
        }
        finally
        {
            WindowClass.Destroy(child);
            WindowClass.Destroy(parent);
        }
    }
}

public sealed class ShaderThumbnailTests : TempFolderTests
{
    [Fact]
    public async Task Renders_a_shader_offscreen_and_caches_the_png()
    {
        var shader = Path.Combine(Dir, "red.hlsl");
        await File.WriteAllTextAsync(shader, "float4 main() : SV_Target { return float4(1, 0, 0, 1); }", TestContext.Current.CancellationToken);

        var png = ShaderThumbnailer.GetOrCreate(shader, Dir);

        Assert.NotNull(png);
        var pixels = await StillImage.DecodeAsync(png, 8, 8, FitMode.Stretch);
        Assert.True(Bgra.At(pixels, 8, 4, 4).IsNear(Bgra.Red, 3));
        Assert.Equal(png, ShaderThumbnailer.GetOrCreate(shader, Dir));
    }

    [Fact]
    public void A_broken_shader_has_no_thumbnail()
    {
        var shader = Path.Combine(Dir, "bad.hlsl");
        File.WriteAllText(shader, "esto no compila");
        Assert.Null(ShaderThumbnailer.GetOrCreate(shader, Dir));
    }

    [Fact]
    public void Every_bundled_shader_renders_something()
    {
        var shaders = Path.Combine(FindRepository(), "catalog", "shaders");
        var files = Directory.GetFiles(shaders, "*.hlsl");
        Assert.True(files.Length >= 5);
        foreach (var file in files)
        {
            var pixels = ShaderRenderer.RenderStill(File.ReadAllText(file), 64, 36, 3f);
            Assert.True(pixels is not null, Path.GetFileName(file));
            Assert.True(pixels.Distinct().Count() > 4, Path.GetFileName(file));
        }
    }

    private static string FindRepository([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Theory]
    [InlineData(60, 15u)]
    [InlineData(30, 30u)]
    public void Frame_interval_matches_the_windows_timer(int fps, uint expected) =>
        Assert.Equal(expected, ShaderRenderer.FrameInterval(fps));

    [Fact]
    public void Shader_time_stays_precise_after_days_running()
    {
        const double Frame = 1 / 60.0;
        var time = 0.0;
        for (var hour = 0; hour < 24 * 7; hour++)
        {
            time = ShaderRenderer.AdvanceTime(time, 3600);
        }

        // Dos fotogramas seguidos tienen que seguir separados por un fotograma también como float.
        var step = (float)ShaderRenderer.AdvanceTime(ShaderRenderer.TimeWrapSeconds - 1, Frame) - (float)(ShaderRenderer.TimeWrapSeconds - 1);
        Assert.InRange(step, Frame * 0.8, Frame * 1.2);
        Assert.InRange(time, 0, ShaderRenderer.TimeWrapSeconds);
    }

    [Fact]
    public async Task Many_requests_for_the_same_shader_give_one_thumbnail()
    {
        var shader = Path.Combine(Dir, "blue.hlsl");
        await File.WriteAllTextAsync(shader, "float4 main() : SV_Target { return float4(0, 0, 1, 1); }", TestContext.Current.CancellationToken);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => ShaderThumbnailer.GetOrCreate(shader, Dir))));

        Assert.NotNull(Assert.Single(results.Distinct()));
        Assert.Single(Directory.GetFiles(Dir, "*.png"));
        Assert.Empty(Directory.GetFiles(Dir, "*.tmp"));
    }
}

[Collection("Ventanas del motor")] // WindowClass es de un solo hilo, como el motor
public sealed class WindowFadeTests
{
    private const uint Done = Native.WM_APP + 99;

    private static nint CreateLayered(MessageHandler handler)
    {
        var hwnd = WindowClass.Create("fundido", Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED, Native.WS_POPUP, 0, 0, 10, 10, handler);
        Native.SetLayeredWindowAttributes(hwnd, 0, 0, Native.LWA_ALPHA);
        return hwnd;
    }

    private static byte AlphaOf(nint hwnd)
    {
        Assert.True(Native.GetLayeredWindowAttributes(hwnd, out _, out var alpha, out _));
        return alpha;
    }

    [Fact]
    public void Opacity_only_goes_up_and_starts_and_ends_gently()
    {
        var steps = Enumerable.Range(0, 61).Select(i => (int)WindowFade.AlphaAt(i / 60.0)).ToList();
        Assert.Equal(0, steps[0]);
        Assert.Equal(128, steps[30]);
        Assert.Equal(255, steps[60]);
        Assert.Equal(steps.Order(), steps);
        Assert.True(steps[3] < 4 && steps[57] > 251);
        Assert.Equal((0, 255), (WindowFade.AlphaAt(-1), WindowFade.AlphaAt(2)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    public void The_window_ends_opaque_and_says_so(int milliseconds)
    {
        var finished = false;
        var hwnd = CreateLayered((_, message, _, _) =>
        {
            finished |= message == Done;
            return null;
        });
        using var fade = new WindowFade(hwnd, TimeSpan.FromMilliseconds(milliseconds), Done);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!finished && clock.ElapsedMilliseconds < 5000 && Native.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            Native.DispatchMessageW(msg);
        }

        Assert.True(finished);
        Assert.True(clock.ElapsedMilliseconds >= milliseconds - 50);
        Assert.Equal(255, AlphaOf(hwnd));
        WindowClass.Destroy(hwnd);
    }

    [Fact]
    public void Disposing_halfway_stops_the_fade()
    {
        var hwnd = CreateLayered((_, _, _, _) => null);
        var fade = new WindowFade(hwnd, TimeSpan.FromSeconds(30), Done);
        Thread.Sleep(50);
        fade.Dispose();
        var alpha = AlphaOf(hwnd);
        Thread.Sleep(50);
        Assert.Equal(alpha, AlphaOf(hwnd));
        Assert.True(alpha < 255);
        WindowClass.Destroy(hwnd);
    }
}

public sealed class LogRotationTests : TempFolderTests
{
    [Fact]
    public void A_log_that_grew_too_much_is_moved_aside()
    {
        var path = Path.Combine(Dir, "engine.log");
        File.WriteAllText(path, new string('x', 200));

        Log.RotateIfNeeded(path, 500);
        Assert.True(File.Exists(path));

        Log.RotateIfNeeded(path, 100);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(path + ".old"));
    }
}

public sealed class MonitorTests
{
    [Fact]
    public void Every_monitor_has_a_unique_id_and_a_work_area_inside_it()
    {
        var monitors = Monitors.Enumerate();
        Assert.SkipWhen(monitors.Count == 0, "No display attached to this session.");

        Assert.Single(monitors, m => m.IsPrimary);
        Assert.True(monitors[0].IsPrimary);
        Assert.Equal(monitors.Count, monitors.Select(m => m.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(monitors, m =>
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Id));
            Assert.False(m.Bounds.IsEmpty);
            Assert.True(m.Bounds.Contains(m.WorkArea));
        });
    }

    [Fact]
    public void Ids_do_not_change_between_two_enumerations()
    {
        var first = Monitors.Enumerate().ToDictionary(m => m.DeviceName, m => m.Id);
        var second = Monitors.Enumerate().ToDictionary(m => m.DeviceName, m => m.Id);
        Assert.Equal(first, second);
    }
}

public sealed class AnimatedWebpTests : TempFolderTests
{
    /// <summary>
    /// Encodes a valid solid-colour lossless WebP bitstream (VP8L chunk payload) using 1-symbol canonical
    /// Huffman codes, so tests can assemble real animated WebP files without external encoders or binary fixtures.
    /// </summary>
    private static byte[] EncodeSolidVp8LPayload(int width, int height, Bgra colour)
    {
        var bits = new List<bool>();
        void Put(int value, int count)
        {
            for (var i = 0; i < count; i++)
            {
                bits.Add(((value >> i) & 1) != 0);
            }
        }

        Put(0x2F, 8);          // VP8L signature
        Put(width - 1, 14);
        Put(height - 1, 14);
        Put(colour.A < 255 ? 1 : 0, 1); // alpha_is_used
        Put(0, 3);             // version = 0
        Put(0, 1);             // no transforms
        Put(0, 1);             // no color cache
        Put(0, 1);             // no meta Huffman codes

        // 5 prefix code groups: Green, Red, Blue, Alpha, Distance. Each is a simple 1-symbol tree.
        void PutSingleSymbol(int symbol)
        {
            Put(1, 1); // is_simple_code = 1
            Put(0, 1); // num_symbols - 1 = 0 (1 symbol)
            if (symbol <= 1)
            {
                Put(0, 1); // is_first_8bits = 0 (1-bit symbol)
                Put(symbol, 1);
            }
            else
            {
                Put(1, 1); // is_first_8bits = 1 (8-bit symbol)
                Put(symbol, 8);
            }
        }

        PutSingleSymbol(colour.G);
        PutSingleSymbol(colour.R);
        PutSingleSymbol(colour.B);
        PutSingleSymbol(colour.A);
        PutSingleSymbol(0); // distance (unused)

        // All 5 trees have 1 symbol => 0 bits per pixel!
        var bytes = new byte[(bits.Count + 7) / 8];
        for (var i = 0; i < bits.Count; i++)
        {
            if (bits[i])
            {
                bytes[i / 8] |= (byte)(1 << (i % 8));
            }
        }

        return bytes;
    }

    private static byte[] BuildAnimatedWebp(int canvasWidth, int canvasHeight,
        params (int Left, int Top, int Width, int Height, Bgra Colour, int DurationMs, bool Dispose, bool NoBlend)[] frames)
    {
        using var body = new MemoryStream();
        void WriteTag(string tag) => body.Write(System.Text.Encoding.ASCII.GetBytes(tag));
        void WriteU32(uint v)
        {
            Span<byte> b = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b, v);
            body.Write(b);
        }

        void WriteU24(int v)
        {
            body.WriteByte((byte)(v & 0xFF));
            body.WriteByte((byte)((v >> 8) & 0xFF));
            body.WriteByte((byte)((v >> 16) & 0xFF));
        }

        WriteTag("WEBP");

        // VP8X chunk (10 bytes): animation (0x02) + alpha (0x10)
        WriteTag("VP8X");
        WriteU32(10);
        body.WriteByte(0x12);
        body.Write([0, 0, 0]);
        WriteU24(canvasWidth - 1);
        WriteU24(canvasHeight - 1);

        // ANIM chunk (6 bytes): transparent background, infinite loop
        WriteTag("ANIM");
        WriteU32(6);
        WriteU32(0);
        body.Write([0, 0]);

        foreach (var f in frames)
        {
            var vp8l = EncodeSolidVp8LPayload(f.Width, f.Height, f.Colour);
            var vp8lPad = vp8l.Length & 1;
            var anmfSize = 16 + 8 + vp8l.Length + vp8lPad;

            WriteTag("ANMF");
            WriteU32((uint)anmfSize);
            WriteU24(f.Left / 2);
            WriteU24(f.Top / 2);
            WriteU24(f.Width - 1);
            WriteU24(f.Height - 1);
            WriteU24(f.DurationMs);
            body.WriteByte((byte)((f.Dispose ? 1 : 0) | (f.NoBlend ? 2 : 0)));

            WriteTag("VP8L");
            WriteU32((uint)vp8l.Length);
            body.Write(vp8l);
            if (vp8lPad == 1)
            {
                body.WriteByte(0);
            }

            if ((anmfSize & 1) == 1)
            {
                body.WriteByte(0);
            }
        }

        var payload = body.ToArray();
        var riff = new byte[8 + payload.Length];
        System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(riff, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(riff.AsSpan(4, 4), (uint)payload.Length);
        payload.CopyTo(riff, 8);
        return riff;
    }

    private static async Task<bool> CanDecodeWebpWithWicAsync()
    {
        try
        {
            var vp8l = EncodeSolidVp8LPayload(1, 1, Bgra.Red);
            var riff = new byte[12 + 8 + vp8l.Length + (vp8l.Length & 1)];
            "RIFF"u8.CopyTo(riff);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(riff.AsSpan(4, 4), (uint)(riff.Length - 8));
            "WEBP"u8.CopyTo(riff.AsSpan(8, 4));
            "VP8L"u8.CopyTo(riff.AsSpan(12, 4));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(riff.AsSpan(16, 4), (uint)vp8l.Length);
            vp8l.CopyTo(riff, 20);

            using var stream = new InMemoryRandomAccessStream();
            var writer = new DataWriter(stream);
            writer.WriteBytes(riff);
            await writer.StoreAsync();
            writer.DetachStream();
            stream.Seek(0);
            _ = await BitmapDecoder.CreateAsync(stream);
            return true;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    [Fact]
    public async Task Animated_webp_demuxes_container_without_external_codecs()
    {
        var path = Path.Combine(Dir, "anim.webp");
        var bytes = BuildAnimatedWebp(8, 8,
            (0, 0, 8, 8, Bgra.Red, 60, false, true),
            (2, 2, 4, 4, Bgra.Green, 120, true, false),
            (0, 0, 2, 2, Bgra.Blue, 0, false, true));
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);

        var anim = await WebpAnimatedImage.TryOpenAsync(path, TestContext.Current.CancellationToken);
        Assert.NotNull(anim);
        Assert.Equal((8, 8, 3, 0), (anim.Width, anim.Height, anim.FrameCount, anim.NextIndex));
    }

    [Fact]
    public async Task Animated_webp_demuxes_decodes_and_composites_frames_with_disposal()
    {
        Assert.SkipWhen(!await CanDecodeWebpWithWicAsync(), "Windows WebP Image Extension is not usable on this runner.");

        var path = Path.Combine(Dir, "anim.webp");
        var bytes = BuildAnimatedWebp(8, 8,
            (0, 0, 8, 8, Bgra.Red, 60, false, true),
            (2, 2, 4, 4, Bgra.Green, 120, true, false),
            (0, 0, 2, 2, Bgra.Blue, 0, false, true));
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);

        var anim = await WebpAnimatedImage.TryOpenAsync(path, TestContext.Current.CancellationToken);
        Assert.NotNull(anim);
        Assert.Equal((8, 8, 3), (anim.Width, anim.Height, anim.FrameCount));

        Assert.Equal(TimeSpan.FromMilliseconds(60), await anim.RenderNextAsync());
        Assert.Equal(Bgra.Red, Bgra.At(anim.Canvas, 8, 0, 0));
        Assert.Equal(Bgra.Red, Bgra.At(anim.Canvas, 8, 4, 4));

        Assert.Equal(TimeSpan.FromMilliseconds(120), await anim.RenderNextAsync());
        Assert.Equal(Bgra.Green, Bgra.At(anim.Canvas, 8, 2, 2));
        Assert.Equal(Bgra.Red, Bgra.At(anim.Canvas, 8, 0, 0));

        // Frame 3: duration 0 -> 100 ms default; green patch from frame 2 was disposed to transparent.
        Assert.Equal(TimeSpan.FromMilliseconds(100), await anim.RenderNextAsync());
        Assert.Equal(Bgra.Blue, Bgra.At(anim.Canvas, 8, 0, 0));
        Assert.Equal(Bgra.Clear, Bgra.At(anim.Canvas, 8, 2, 2));
        Assert.Equal(Bgra.Red, Bgra.At(anim.Canvas, 8, 7, 7));
    }

    [Fact]
    public void Non_animated_webp_returns_null()
    {
        Assert.Null(WebpAnimatedImage.TryParse("not a webp"u8.ToArray()));
    }
}

public sealed class MpvFallbackTests
{
    [Fact]
    public void Bundled_libmpv_dll_is_available()
    {
        Assert.True(MpvVideoPlayer.IsAvailable);
    }

    [Fact]
    public void Libmpv_initializes_and_creates_sw_render_context()
    {
        Assert.True(MpvVideoPlayer.SmokeTestRenderContext());
    }
}

public sealed class VideoThumbnailerTests : TempFolderTests
{
    [Fact]
    public async Task Png_encoder_writes_valid_png_decoded_by_wic()
    {
        // 4x2 BGRA buffer: solid terracotta-red (B=58, G=77, R=194, A=255).
        var bgra = new byte[4 * 2 * 4];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = 58;
            bgra[i + 1] = 77;
            bgra[i + 2] = 194;
            bgra[i + 3] = 255;
        }

        var png = Path.Combine(Dir, "thumb.png");
        VideoThumbnailer.WriteRgbPngFromBgra(png, bgra, 4, 2);

        var loaded = await StillImage.DecodeAsync(png, 4, 2, FitMode.Fill);
        Assert.Equal(4 * 2 * 4, loaded.Length);
        Assert.Equal(new Bgra(58, 77, 194, 255), Bgra.At(loaded, 4, 0, 0));
    }

    [Fact]
    public void Cache_key_is_deterministic_and_invalidates_on_file_change()
    {
        var sample = Path.Combine(Dir, "clip.mp4");
        File.WriteAllText(sample, "v1");
        var first = VideoThumbnailer.GetCachePath(sample, Dir);
        var second = VideoThumbnailer.GetCachePath(sample, Dir);

        Assert.NotNull(first);
        Assert.Equal(first, second);

        File.WriteAllText(sample, "v2-longer");
        var third = VideoThumbnailer.GetCachePath(sample, Dir);
        Assert.NotEqual(first, third);
    }

    [Fact]
    public void Cache_key_supports_remote_https_urls_deterministically()
    {
        const string urlA = "https://raw.githubusercontent.com/example/repo/main/Cars/demo.mp4";
        const string urlB = "https://raw.githubusercontent.com/example/repo/main/Anime/other.mp4";

        var first = VideoThumbnailer.GetCachePath(urlA, Dir);
        var second = VideoThumbnailer.GetCachePath($"  {urlA}  ", Dir);
        var other = VideoThumbnailer.GetCachePath(urlB, Dir);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.NotEqual(first, other);
    }
}

public sealed class MpvPreviewSessionTests : TempFolderTests
{
    [Fact]
    public async Task Decodes_animated_gif_frame_into_bgra_buffer_and_disposes_cleanly()
    {
        if (!MpvPreviewSession.IsAvailable)
        {
            return;
        }

        var gif = Path.Combine(Dir, "preview.gif");
        await Fixtures.WriteGifAsync(gif,
            (0, 0, 32, 18, Bgra.Red, 8, 1),
            (0, 0, 32, 18, Bgra.Blue, 8, 1));

        using var frameReady = new ManualResetEventSlim(false);
        string? failure = null;
        using var session = new MpvPreviewSession(
            gif,
            64,
            36,
            onFrameReady: () => frameReady.Set(),
            onFailed: reason =>
            {
                failure = reason;
                frameReady.Set();
            });

        Assert.True(frameReady.Wait(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken), "libmpv no entregó el primer fotograma a tiempo.");
        Assert.Null(failure);

        var pixels = new byte[64 * 36 * 4];
        Assert.True(session.CopyLatestFrame(pixels));
        var center = Bgra.At(pixels, 64, 32, 18);
        Assert.True(center.IsNear(Bgra.Red, 60) || center.IsNear(Bgra.Blue, 60), $"Color inesperado: {center}");
    }

    [Fact]
    public void Reports_failure_for_missing_file_without_blocking()
    {
        if (!MpvPreviewSession.IsAvailable)
        {
            return;
        }

        using var failed = new ManualResetEventSlim(false);
        string? reason = null;
        using var session = new MpvPreviewSession(
            Path.Combine(Dir, "no-existe.mp4"),
            64,
            36,
            onFrameReady: () => { },
            onFailed: msg =>
            {
                reason = msg;
                failed.Set();
            });

        Assert.True(failed.Wait(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }
}

public sealed class ShaderRendererTests : TempFolderTests
{
    [Fact]
    public void Compiles_valid_hlsl_pixel_shader_with_aether_params_cbuffer()
    {
        const string hlsl = """
            cbuffer AetherParams : register(b0)
            {
                float2 uResolution;
                float uTime;
                float uDelta;
                float2 uMouse;
                float2 uPadding;
            };
            float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
            {
                return float4(uv.x, uv.y, frac(uTime + uMouse.x), 1.0);
            }
            """;

        var ok = ShaderRenderer.TryCompilePixelShader(hlsl, "test.hlsl", out var bytecode, out var error);
        Assert.True(ok, error);
        Assert.Null(error);
        Assert.NotEmpty(bytecode);
    }

    [Fact]
    public void Reports_compiler_error_for_invalid_hlsl()
    {
        var ok = ShaderRenderer.TryCompilePixelShader("float4 main() : SV_Target { return broken; }", "bad.hlsl", out var bytecode, out var error);
        Assert.False(ok);
        Assert.Empty(bytecode);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Autostart_prefers_native_engine_when_present_beside_app_exe()
    {
        var fakeApp = Path.Combine(Dir, "AetherWall.exe");
        var fakeEngine = Path.Combine(Dir, EngineHost.NativeExeName);
        File.WriteAllBytes(fakeApp, []);

        Assert.Equal($"\"{fakeApp}\" {EngineHost.CommandLineSwitch}", Autostart.CommandFor(fakeApp));

        File.WriteAllBytes(fakeEngine, []);
        Assert.Equal($"\"{fakeEngine}\"", Autostart.CommandFor(fakeApp));
    }
}
