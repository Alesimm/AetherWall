using AetherWall.Core;
using Xunit;

namespace AetherWall.Core.Tests;

public sealed class MediaFormatsTests
{
    [Theory]
    [InlineData(@"C:\a\photo.JPG", WallpaperKind.Image)]
    [InlineData(@"C:\a\anim.webp", WallpaperKind.Image)]
    [InlineData(@"C:\a\clip.mp4", WallpaperKind.Video)]
    [InlineData(@"C:\a\clip.WebM", WallpaperKind.Video)]
    public void Recognises_supported_types(string path, WallpaperKind expected)
    {
        Assert.True(MediaFormats.TryGetKind(path, out var kind));
        Assert.Equal(expected, kind);
    }

    [Theory]
    [InlineData(@"C:\a\run.exe")]
    [InlineData(@"C:\a\page.html")]
    [InlineData(@"C:\a\noextension")]
    public void Rejects_everything_else(string path) => Assert.False(MediaFormats.TryGetKind(path, out _));
}

public sealed class GeometryTests
{
    [Fact]
    public void Cover_scales_wide_source_by_height_and_crops_sides()
    {
        var l = Layout.Cover(3840, 1080, 1920, 1080);
        Assert.Equal(new CoverLayout(3840, 1080, 960, 0), l);
    }

    [Fact]
    public void Cover_scales_tall_source_by_width_and_crops_top_bottom()
    {
        var l = Layout.Cover(1000, 2000, 500, 500);
        Assert.Equal(new CoverLayout(500, 1000, 0, 250), l);
    }

    [Fact]
    public void Cover_never_returns_less_than_the_target()
    {
        var l = Layout.Cover(1921, 1081, 1920, 1080);
        Assert.True(l.ScaledWidth >= 1920 && l.ScaledHeight >= 1080);
    }

    [Fact]
    public void Cover_rejects_empty_sizes() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Layout.Cover(0, 10, 10, 10));

    [Fact]
    public void Fullscreen_window_covers_its_monitor_even_with_negative_coordinates()
    {
        var monitor = new RectI(-1920, 0, 0, 1080);
        Assert.True(PausePolicy.CoversMonitor(new RectI(-1920, 0, 0, 1080), monitor));
        Assert.True(PausePolicy.CoversMonitor(new RectI(-1928, -8, 8, 1088), monitor));
    }

    [Fact]
    public void Maximised_window_above_the_taskbar_does_not_cover_the_monitor()
    {
        var monitor = new RectI(0, 0, 1920, 1080);
        Assert.False(PausePolicy.CoversMonitor(new RectI(0, 0, 1920, 1032), monitor));
        Assert.False(PausePolicy.CoversMonitor(new RectI(-1920, 0, 0, 1080), monitor));
    }
}

public sealed class PausePolicyTests
{
    [Fact]
    public void Runs_when_nothing_asks_for_a_pause() =>
        Assert.False(PausePolicy.ShouldPause(new PauseInputs(false, false, false, false, true)));

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void User_lock_and_display_off_always_pause(bool user, bool locked, bool displayOff) =>
        Assert.True(PausePolicy.ShouldPause(new PauseInputs(user, locked, displayOff, false, false)));

    [Fact]
    public void Fullscreen_pauses_only_when_the_option_is_enabled()
    {
        Assert.True(PausePolicy.ShouldPause(new PauseInputs(false, false, false, true, true)));
        Assert.False(PausePolicy.ShouldPause(new PauseInputs(false, false, false, true, false)));
    }
}

public sealed class StoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aetherwall-tests-" + Guid.NewGuid().ToString("N"));

    public StoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var state = Stores.State(Path.Combine(_dir, "state.json")).Load();
        Assert.Empty(state.Assignments);
        Assert.True(state.Muted);
        Assert.True(state.PauseOnFullscreen);
    }

    [Fact]
    public void State_round_trips_and_monitor_keys_ignore_case()
    {
        var store = Stores.State(Path.Combine(_dir, "state.json"));
        var state = new AppState { Muted = false };
        state.Assignments[@"\\.\DISPLAY1"] = @"C:\w\a.mp4";
        store.Save(state);

        var loaded = store.Load();
        Assert.False(loaded.Muted);
        Assert.Equal(@"C:\w\a.mp4", loaded.Assignments[@"\\.\display1"]);
    }

    [Fact]
    public void Corrupt_file_gives_defaults_and_keeps_a_copy()
    {
        var path = Path.Combine(_dir, "state.json");
        File.WriteAllText(path, "{ not json");
        var state = Stores.State(path).Load();
        Assert.Empty(state.Assignments);
        Assert.True(File.Exists(path + ".corrupt"));
    }

    [Fact]
    public void Library_adds_once_per_path_and_persists()
    {
        var path = Path.Combine(_dir, "library.json");
        var library = new Library(Stores.Library(path));

        var first = library.Add(Path.Combine(_dir, "One.mp4"), out var added1);
        var again = library.Add(Path.Combine(_dir, "one.MP4"), out var added2);

        Assert.NotNull(first);
        Assert.True(added1);
        Assert.False(added2);
        Assert.Equal(first!.Id, again!.Id);
        Assert.Single(new Library(Stores.Library(path)).Items);
        Assert.Equal(WallpaperKind.Video, first.Kind);
    }

    [Fact]
    public void Library_ignores_unsupported_files_and_removes_by_id()
    {
        var library = new Library(Stores.Library(Path.Combine(_dir, "library.json")));
        Assert.Null(library.Add(Path.Combine(_dir, "virus.exe"), out _));

        var item = library.Add(Path.Combine(_dir, "pic.png"), out _)!;
        Assert.True(library.Remove(item.Id));
        Assert.False(library.Remove(item.Id));
        Assert.Empty(library.Items);
    }
}
