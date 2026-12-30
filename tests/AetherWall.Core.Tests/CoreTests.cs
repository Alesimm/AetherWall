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
    [InlineData(@"C:\a\clip.ts", WallpaperKind.Video)]
    [InlineData(@"C:\a\clip.ogv", WallpaperKind.Video)]
    [InlineData(@"C:\a\scene.awp", WallpaperKind.Web)]
    [InlineData(@"C:\a\scene.html", WallpaperKind.Web)]
    [InlineData(@"C:\a\aurora.hlsl", WallpaperKind.Shader)]
    public void Recognises_supported_types(string path, WallpaperKind expected)
    {
        Assert.True(MediaFormats.TryGetKind(path, out var kind));
        Assert.Equal(expected, kind);
    }

    [Theory]
    [InlineData(@"C:\a\loop.GIF", true)]
    [InlineData(@"C:\a\loop.webp", true)]
    [InlineData(@"C:\a\photo.png", false)]
    [InlineData(@"C:\a\clip.mp4", false)]
    public void Knows_which_images_can_be_animated(string path, bool expected) =>
        Assert.Equal(expected, MediaFormats.MayBeAnimated(path));

    [Theory]
    [InlineData(@"C:\a\run.exe")]
    [InlineData(@"C:\a\readme.txt")]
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

public sealed class PlacementTests
{
    [Fact]
    public void Fill_matches_cover_and_fills_the_target()
    {
        var p = Layout.Place(3840, 1080, 1920, 1080, FitMode.Fill);
        Assert.Equal((3840, 1080), (p.ScaledWidth, p.ScaledHeight));
        Assert.Equal(new RectI(960, 0, 2880, 1080), p.Source);
        Assert.Equal(new RectI(0, 0, 1920, 1080), p.Dest);
        Assert.True(p.CoversTarget(1920, 1080));
    }

    [Fact]
    public void Fit_keeps_the_whole_picture_and_centres_it()
    {
        var p = Layout.Place(1000, 1000, 1920, 1080, FitMode.Fit);
        Assert.Equal((1080, 1080), (p.ScaledWidth, p.ScaledHeight));
        Assert.Equal(new RectI(0, 0, 1080, 1080), p.Source);
        Assert.Equal(new RectI(420, 0, 1500, 1080), p.Dest);
        Assert.False(p.CoversTarget(1920, 1080));
    }

    [Fact]
    public void Stretch_ignores_proportions()
    {
        var p = Layout.Place(1000, 1000, 1920, 1080, FitMode.Stretch);
        Assert.Equal((1920, 1080), (p.ScaledWidth, p.ScaledHeight));
        Assert.True(p.CoversTarget(1920, 1080));
    }

    [Fact]
    public void Center_never_scales_and_crops_what_does_not_fit()
    {
        var small = Layout.Place(800, 600, 1920, 1080, FitMode.Center);
        Assert.Equal((800, 600), (small.ScaledWidth, small.ScaledHeight));
        Assert.Equal(new RectI(560, 240, 1360, 840), small.Dest);

        var large = Layout.Place(3840, 2160, 1920, 1080, FitMode.Center);
        Assert.Equal(new RectI(960, 540, 2880, 1620), large.Source);
        Assert.True(large.CoversTarget(1920, 1080));

        var mixed = Layout.Place(3000, 500, 1920, 1080, FitMode.Center);
        Assert.Equal(new RectI(540, 0, 2460, 500), mixed.Source);
        Assert.Equal(new RectI(0, 290, 1920, 790), mixed.Dest);
    }

    [Theory]
    [InlineData(FitMode.Fill)]
    [InlineData(FitMode.Fit)]
    [InlineData(FitMode.Stretch)]
    [InlineData(FitMode.Center)]
    public void Source_and_dest_always_have_the_same_size_and_stay_in_bounds(FitMode mode)
    {
        foreach (var (sw, sh) in new[] { (7680, 4320), (1, 1), (333, 4001), (1921, 1079), (2160, 3840) })
        {
            var p = Layout.Place(sw, sh, 1920, 1080, mode);
            Assert.Equal((p.Source.Width, p.Source.Height), (p.Dest.Width, p.Dest.Height));
            Assert.True(new RectI(0, 0, 1920, 1080).Contains(p.Dest));
            Assert.True(new RectI(0, 0, p.ScaledWidth, p.ScaledHeight).Contains(p.Source));
            Assert.False(p.Dest.IsEmpty);
        }
    }
}

public sealed class PausePolicyTests
{
    private static readonly RectI Monitor = new(0, 0, 1920, 1080);
    private static readonly RectI WorkArea = new(0, 0, 1920, 1032);

    [Fact]
    public void Runs_when_nothing_asks_for_a_pause() =>
        Assert.False(PausePolicy.ShouldPause(new PauseInputs(false, false, false, false)));

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void Any_single_reason_pauses(bool user, bool locked, bool displayOff, bool hidden) =>
        Assert.True(PausePolicy.ShouldPause(new PauseInputs(user, locked, displayOff, hidden)));

    [Fact]
    public void Fullscreen_window_hides_the_wallpaper_in_both_modes_but_not_when_disabled()
    {
        RectI[] windows = [new(0, 0, 1920, 1080)];
        Assert.True(PausePolicy.IsHidden(Monitor, WorkArea, windows, PauseMode.Fullscreen));
        Assert.True(PausePolicy.IsHidden(Monitor, WorkArea, windows, PauseMode.Covered));
        Assert.False(PausePolicy.IsHidden(Monitor, WorkArea, windows, PauseMode.Never));
    }

    [Fact]
    public void Maximized_window_hides_the_wallpaper_only_in_covered_mode()
    {
        // What Windows reports for a maximized window: the work area plus an invisible 8 px frame.
        RectI[] windows = [new(-8, -8, 1928, 1040)];
        Assert.True(PausePolicy.IsHidden(Monitor, WorkArea, windows, PauseMode.Covered));
        Assert.False(PausePolicy.IsHidden(Monitor, WorkArea, windows, PauseMode.Fullscreen));
    }

    [Fact]
    public void Two_windows_side_by_side_hide_the_wallpaper()
    {
        RectI[] windows = [new(0, 0, 960, 1032), new(960, 0, 1920, 1032)];
        Assert.True(PausePolicy.IsHidden(Monitor, WorkArea, windows, PauseMode.Covered));
    }

    [Fact]
    public void A_window_that_leaves_part_of_the_desktop_in_view_does_not_pause()
    {
        Assert.False(PausePolicy.IsHidden(Monitor, WorkArea, [new(0, 0, 960, 1032)], PauseMode.Covered));
        Assert.False(PausePolicy.IsHidden(Monitor, WorkArea, [new(100, 100, 1500, 900)], PauseMode.Covered));
        Assert.False(PausePolicy.IsHidden(Monitor, WorkArea, [], PauseMode.Covered));
    }

    [Fact]
    public void A_window_on_another_monitor_does_not_count()
    {
        RectI[] windows = [new(-1920, 0, 0, 1080)];
        Assert.False(PausePolicy.IsHidden(Monitor, WorkArea, windows, PauseMode.Covered));
        Assert.True(PausePolicy.IsHidden(new RectI(-1920, 0, 0, 1080), new RectI(-1920, 0, 0, 1032), windows, PauseMode.Fullscreen));
    }

    [Fact]
    public void Thin_gaps_between_windows_are_tolerated_but_a_visible_strip_is_not()
    {
        // 4 px gap between two snapped windows: under 1 % of the work area.
        Assert.True(PausePolicy.IsHidden(Monitor, WorkArea, [new(0, 0, 958, 1032), new(962, 0, 1920, 1032)], PauseMode.Covered));
        // 100 px strip left open.
        Assert.False(PausePolicy.IsHidden(Monitor, WorkArea, [new(0, 0, 900, 1032), new(1000, 0, 1920, 1032)], PauseMode.Covered));
    }

    [Fact]
    public void Uncovered_area_handles_overlapping_and_nested_windows()
    {
        var region = new RectI(0, 0, 100, 100);
        Assert.Equal(10_000, PausePolicy.UncoveredArea(region, []));
        Assert.Equal(7_500, PausePolicy.UncoveredArea(region, [new(25, 25, 75, 75)]));
        Assert.Equal(7_500, PausePolicy.UncoveredArea(region, [new(25, 25, 75, 75), new(30, 30, 60, 60)]));
        Assert.Equal(5_000, PausePolicy.UncoveredArea(region, [new(-50, -50, 50, 200)]));
        Assert.Equal(0, PausePolicy.UncoveredArea(region, [new(0, 0, 60, 100), new(40, 0, 100, 100)]));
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
        Assert.Equal(PauseMode.Covered, state.Pause);
        Assert.Equal(FitMode.Fill, state.Fit);
        Assert.Equal(AppState.CurrentSchema, state.Schema);
    }

    [Theory]
    [InlineData("true", PauseMode.Covered)]
    [InlineData("false", PauseMode.Never)]
    public void State_written_by_the_first_prototype_is_migrated(string pauseOnFullscreen, PauseMode expected)
    {
        var path = Path.Combine(_dir, "state.json");
        File.WriteAllText(path, """{ "Schema": 1, "Assignments": { "\\\\.\\DISPLAY1": "C:\\w\\a.mp4" }, "Muted": false, "PauseOnFullscreen": """ + pauseOnFullscreen + " }");
        var store = Stores.State(path);

        var state = store.Load();
        Assert.Equal(expected, state.Pause);
        Assert.Equal(AppState.CurrentSchema, state.Schema);
        Assert.False(state.Muted);
        Assert.True(state.TryGetAssignment("stable-id", @"\\.\DISPLAY1", out var file));
        Assert.Equal(@"C:\w\a.mp4", file);

        store.Save(state);
        Assert.DoesNotContain("PauseOnFullscreen", File.ReadAllText(path));
        Assert.Equal(expected, store.Load().Pause);
    }

    [Fact]
    public void Assignments_prefer_the_stable_id_and_replace_the_old_device_name_entry()
    {
        var state = new AppState();
        state.Assignments[@"\\.\DISPLAY1"] = "old.png";
        Assert.True(state.TryGetAssignment("id-1", @"\\.\DISPLAY1", out var before));
        Assert.Equal("old.png", before);

        state.SetAssignment("id-1", @"\\.\DISPLAY1", "new.png");
        Assert.Single(state.Assignments);
        Assert.True(state.TryGetAssignment("id-1", @"\\.\DISPLAY1", out var after));
        Assert.Equal("new.png", after);

        Assert.True(state.ClearAssignment("id-1", @"\\.\DISPLAY1"));
        Assert.False(state.ClearAssignment("id-1", @"\\.\DISPLAY1"));
        Assert.False(state.TryGetAssignment("id-1", @"\\.\DISPLAY1", out _));
    }

    [Fact]
    public void Transition_is_smooth_by_default_also_for_older_files_and_can_be_turned_off()
    {
        var path = Path.Combine(_dir, "state.json");
        File.WriteAllText(path, "{ \"Schema\": 3 }");
        var store = Stores.State(path);
        var state = store.Load();
        Assert.Equal(1000, state.TransitionMs);

        state.TransitionMs = 0;
        store.Save(state);
        Assert.Equal(0, store.Load().TransitionMs);
    }

    [Fact]
    public void Settings_round_trip()
    {
        var store = Stores.State(Path.Combine(_dir, "state.json"));
        store.Save(new AppState { Pause = PauseMode.Fullscreen, Fit = FitMode.Center });
        var loaded = store.Load();
        Assert.Equal(PauseMode.Fullscreen, loaded.Pause);
        Assert.Equal(FitMode.Center, loaded.Fit);
    }

    [Fact]
    public void Engine_status_round_trips()
    {
        var store = Stores.Status(Path.Combine(_dir, "engine-status.json"));
        Assert.Empty(store.Load().Problems);
        store.Save(new EngineStatus { Problems = [new EngineProblem("1", "a.mp4", "No se puede reproducir")] });
        Assert.Equal(new EngineProblem("1", "a.mp4", "No se puede reproducir"), Assert.Single(store.Load().Problems));
    }

    [Fact]
    public void Favorites_persist_and_unknown_ids_are_ignored()
    {
        var path = Path.Combine(_dir, "library.json");
        var library = new Library(Stores.Library(path));
        var item = library.Add(Path.Combine(_dir, "pic.png"), out _)!;
        Assert.False(item.Favorite);

        Assert.True(library.SetFavorite(item.Id, true)!.Favorite);
        Assert.True(new Library(Stores.Library(path)).Items[0].Favorite);
        Assert.False(library.SetFavorite(item.Id, false)!.Favorite);
        Assert.Null(library.SetFavorite("nope", true));
    }

    [Fact]
    public void Library_written_before_favorites_existed_still_loads()
    {
        var path = Path.Combine(_dir, "library.json");
        File.WriteAllText(path, """{ "Schema": 1, "Items": [ { "Id": "a", "Path": "C:\\w\\a.png", "Kind": "Image", "AddedUtc": "2026-12-09T00:00:00+00:00" } ] }""");
        var item = Assert.Single(new Library(Stores.Library(path)).Items);
        Assert.False(item.Favorite);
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
    public async Task Load_waits_for_a_file_that_is_busy_for_a_moment()
    {
        var path = Path.Combine(_dir, "ocupado.json");
        var store = Stores.State(path);
        store.Save(new AppState { Volume = 71 });
        var busy = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var release = Task.Run(async () =>
        {
            await Task.Delay(50);
            await busy.DisposeAsync();
        }, TestContext.Current.CancellationToken);

        Assert.Equal(71, store.Load().Volume);
        await release;
    }

    [Fact]
    public void A_failed_save_keeps_the_old_file_and_leaves_no_leftovers()
    {
        var path = Path.Combine(_dir, "bloqueado.json");
        var store = Stores.State(path);
        store.Save(new AppState { Volume = 12 });
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() => store.Save(new AppState { Volume = 99 }));
        }

        Assert.Equal(12, store.Load().Volume);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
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

    [Fact]
    public void Sqlite_library_persists_items_favorites_collections_and_migrates_legacy_json()
    {
        // Seed a legacy library.json with one favorite item.
        var jsonPath = Path.Combine(_dir, "library.json");
        var legacy = new Library(Stores.Library(jsonPath));
        var legacyItem = legacy.Add(Path.Combine(_dir, "old.mp4"), out _)!;
        legacy.SetFavorite(legacyItem.Id, true);

        // Opening SQLite with legacyJsonPath migrates automatically.
        var dbPath = Path.Combine(_dir, "library.db");
        var lib = new Library(new SqliteLibraryStore(dbPath, jsonPath));
        Assert.Single(lib.Items);
        Assert.Equal(legacyItem.Id, lib.Items[0].Id);
        Assert.True(lib.Items[0].Favorite);

        var second = lib.Add(Path.Combine(_dir, "new.png"), out var added)!;
        Assert.True(added);

        var col = lib.CreateCollection("  Anime  ");
        Assert.NotNull(col);
        Assert.Equal("Anime", col.Name);
        Assert.Equal(col.Id, lib.CreateCollection("anime")!.Id); // case-insensitive dedupe

        Assert.True(lib.AddToCollection(col.Id, legacyItem.Id));
        Assert.False(lib.AddToCollection(col.Id, legacyItem.Id)); // already in collection
        Assert.True(lib.AddToCollection(col.Id, second.Id));

        // Reload from disk and verify full persistence.
        var reloaded = new Library(new SqliteLibraryStore(dbPath, jsonPath));
        Assert.Equal(2, reloaded.Items.Count);
        Assert.Single(reloaded.Collections);
        Assert.True(reloaded.IsInCollection(col.Id, legacyItem.Id));
        Assert.True(reloaded.IsInCollection(col.Id, second.Id));

        // Removing an item cleans up its membership; deleting collection leaves items intact.
        Assert.True(reloaded.Remove(second.Id));
        Assert.False(reloaded.IsInCollection(col.Id, second.Id));
        Assert.True(reloaded.DeleteCollection(col.Id));
        Assert.Empty(reloaded.Collections);
        Assert.Single(reloaded.Items);
    }

    [Fact]
    public void Emptying_the_library_does_not_bring_back_legacy_items()
    {
        var jsonPath = Path.Combine(_dir, "old-library.json");
        new Library(Stores.Library(jsonPath)).Add(Path.Combine(_dir, "old.mp4"), out _);
        var dbPath = Path.Combine(_dir, "once.db");

        var library = new Library(new SqliteLibraryStore(dbPath, jsonPath));
        Assert.True(library.Remove(Assert.Single(library.Items).Id));

        Assert.Empty(new Library(new SqliteLibraryStore(dbPath, jsonPath)).Items);
    }

    [Fact]
    public void Schema_3_per_monitor_overrides_and_migration()
    {
        var path = Path.Combine(_dir, "state-v2.json");
        File.WriteAllText(path, """
            {
              "Schema": 2,
              "Assignments": { "mon-a": "C:\\a.mp4" },
              "Muted": false,
              "Pause": "Fullscreen",
              "Fit": "Fit"
            }
            """);

        var store = Stores.State(path);
        var state = store.Load();
        Assert.Equal(AppState.CurrentSchema, state.Schema);
        Assert.Equal(PerformanceProfile.Balanced, state.Profile);
        Assert.Equal(FitMode.Fit, state.GetFit("mon-a"));
        Assert.Equal(PauseMode.Fullscreen, state.GetPause("mon-a"));

        state.Profile = PerformanceProfile.Eco;
        state.SetMonitorFit("mon-a", FitMode.Center);
        state.SetMonitorPause("mon-a", PauseMode.Never);
        store.Save(state);

        var reloaded = store.Load();
        Assert.Equal(PerformanceProfile.Eco, reloaded.Profile);
        Assert.Equal(FitMode.Center, reloaded.GetFit("mon-a"));
        Assert.Equal(PauseMode.Never, reloaded.GetPause("mon-a"));
        Assert.Equal(FitMode.Fit, reloaded.GetFit("mon-b")); // falls back to global

        reloaded.SetMonitorFit("mon-a", null);
        reloaded.SetMonitorPause("mon-a", null);
        Assert.Empty(reloaded.MonitorOverrides);
    }
}

public sealed class DeepSuspendAndProfileTests
{
    [Fact]
    public void Deep_suspend_transitions_after_threshold_and_resets_on_resume()
    {
        var tracker = new DeepSuspendTracker();
        var threshold = TimeSpan.FromMinutes(5);

        Assert.Equal(MonitorPowerState.Running, tracker.Update(false, TimeSpan.FromSeconds(0), threshold));
        Assert.Equal(MonitorPowerState.Paused, tracker.Update(true, TimeSpan.FromSeconds(10), threshold));
        Assert.Equal(MonitorPowerState.Paused, tracker.Update(true, TimeSpan.FromSeconds(309), threshold));
        Assert.Equal(MonitorPowerState.DeepSuspended, tracker.Update(true, TimeSpan.FromSeconds(310), threshold));

        // Resuming resets back to Running and restarts the countdown next time.
        Assert.Equal(MonitorPowerState.Running, tracker.Update(false, TimeSpan.FromSeconds(315), threshold));
        Assert.Equal(MonitorPowerState.Paused, tracker.Update(true, TimeSpan.FromSeconds(320), threshold));
        Assert.Equal(MonitorPowerState.Paused, tracker.Update(true, TimeSpan.FromSeconds(619), threshold));
        Assert.Equal(MonitorPowerState.DeepSuspended, tracker.Update(true, TimeSpan.FromSeconds(620), threshold));

        // Infinite threshold never enters DeepSuspended.
        var never = new DeepSuspendTracker();
        Assert.Equal(MonitorPowerState.Paused, never.Update(true, TimeSpan.Zero, Timeout.InfiniteTimeSpan));
        Assert.Equal(MonitorPowerState.Paused, never.Update(true, TimeSpan.FromHours(12), Timeout.InfiniteTimeSpan));
    }

    [Fact]
    public void Performance_presets_match_documented_profiles()
    {
        var eco = PerformancePreset.For(PerformanceProfile.Eco);
        var balanced = PerformancePreset.For(PerformanceProfile.Balanced);
        var high = PerformancePreset.For(PerformanceProfile.HighPerformance);

        Assert.Equal(TimeSpan.FromSeconds(60), eco.DeepSuspendAfter);
        Assert.Equal(EcoQoSMode.Always, eco.EcoQoS);
        Assert.True(eco.GifCacheBudgetBytes < balanced.GifCacheBudgetBytes);

        Assert.Equal(TimeSpan.FromMinutes(5), balanced.DeepSuspendAfter);
        Assert.Equal(EcoQoSMode.WhenPaused, balanced.EcoQoS);

        Assert.Equal(Timeout.InfiniteTimeSpan, high.DeepSuspendAfter);
        Assert.Equal(EcoQoSMode.Never, high.EcoQoS);
    }
}

public sealed class IpcTests
{
    [Fact]
    public async Task Client_and_server_exchange_requests_over_named_pipe()
    {
        var pipeName = "AetherWall.Test.Pipe." + Guid.NewGuid().ToString("N");
        using var server = new IpcServer(pipeName, req => req.Command switch
        {
            IpcCommands.Ping => new IpcResponse(true),
            IpcCommands.Status => new IpcResponse(true, Paused: true, ActiveMonitors: 2, DeepSuspendedMonitors: 1, WorkingSetBytes: 42_000_000),
            _ => new IpcResponse(false, Error: "unknown"),
        });

        var ping = await IpcClient.SendAsync(new IpcRequest(IpcCommands.Ping), pipeName, timeoutMs: 5000, ct: TestContext.Current.CancellationToken);
        Assert.NotNull(ping);
        Assert.True(ping.Ok);

        var status = await IpcClient.SendAsync(new IpcRequest(IpcCommands.Status), pipeName, timeoutMs: 5000, ct: TestContext.Current.CancellationToken);
        Assert.NotNull(status);
        Assert.True(status.Ok);
        Assert.True(status.Paused);
        Assert.Equal(2, status.ActiveMonitors);
        Assert.Equal(1, status.DeepSuspendedMonitors);
        Assert.Equal(42_000_000, status.WorkingSetBytes);

        var bad = await IpcClient.SendAsync(new IpcRequest("nope"), pipeName, timeoutMs: 5000, ct: TestContext.Current.CancellationToken);
        Assert.NotNull(bad);
        Assert.False(bad.Ok);
    }

    [Fact]
    public async Task A_malformed_request_does_not_kill_the_server()
    {
        var pipeName = "AetherWall.Test.Pipe." + Guid.NewGuid().ToString("N");
        using var server = new IpcServer(pipeName, _ => new IpcResponse(true));
        var ct = TestContext.Current.CancellationToken;

        await using (var raw = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous))
        {
            await raw.ConnectAsync(5000, ct);
            await raw.WriteAsync(new byte[] { 3, 0, 0, 0, (byte)'n', (byte)'o', (byte)'{' }, ct);
            await raw.FlushAsync(ct);
        }

        var ping = await IpcClient.SendAsync(new IpcRequest(IpcCommands.Ping), pipeName, timeoutMs: 5000, ct: ct);
        Assert.True(ping?.Ok);
    }

    [Fact]
    public async Task Client_returns_null_when_no_server_is_running()
    {
        var response = await IpcClient.SendAsync(new IpcRequest(IpcCommands.Ping),
            "AetherWall.Missing.Pipe." + Guid.NewGuid().ToString("N"), timeoutMs: 100, ct: TestContext.Current.CancellationToken);
        Assert.Null(response);
    }
}

public sealed class BgraResamplerTests
{
    [Fact]
    public void Compute_animated_target_downscales_4k_to_1080p_and_never_upscales()
    {
        Assert.Equal((1920, 1080), BgraResampler.ComputeAnimatedTargetSize(3840, 2160, 1920, 1080, FitMode.Fill));
        Assert.Equal((1920, 1080), BgraResampler.ComputeAnimatedTargetSize(3840, 2160, 1920, 1080, FitMode.Fit));
        Assert.Equal((1920, 1080), BgraResampler.ComputeAnimatedTargetSize(3840, 2160, 1920, 1080, FitMode.Stretch));

        // Center keeps original size (unless exceeding GPU texture limit).
        Assert.Equal((3840, 2160), BgraResampler.ComputeAnimatedTargetSize(3840, 2160, 1920, 1080, FitMode.Center));

        // Smaller animations are never upscaled on CPU.
        Assert.Equal((640, 360), BgraResampler.ComputeAnimatedTargetSize(640, 360, 1920, 1080, FitMode.Fill));

        // Dimensions above D3D11 16384 limit are clamped cleanly.
        Assert.Equal((16384, 8192), BgraResampler.ComputeAnimatedTargetSize(20000, 10000, 1920, 1080, FitMode.Center));
    }

    [Fact]
    public void Downscale_averages_blocks_without_color_bleed()
    {
        // 4x4 image: left 2 columns pure blue (255,0,0,255), right 2 columns pure green (0,255,0,255).
        var src = new byte[4 * 4 * 4];
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var i = ((y * 4) + x) * 4;
                if (x < 2)
                {
                    (src[i], src[i + 1], src[i + 2], src[i + 3]) = (255, 0, 0, 255);
                }
                else
                {
                    (src[i], src[i + 1], src[i + 2], src[i + 3]) = (0, 255, 0, 255);
                }
            }
        }

        var dst = new byte[2 * 2 * 4];
        BgraResampler.Downscale(src, 4, 4, dst, 2, 2);

        // Left pixel (0,0) = pure blue, right pixel (1,0) = pure green.
        Assert.Equal((255, 0, 0, 255), (dst[0], dst[1], dst[2], dst[3]));
        Assert.Equal((0, 255, 0, 255), (dst[4], dst[5], dst[6], dst[7]));
    }
}

public sealed class VideoCodecProbeTests
{
    private static byte[] MakeBox(string type, byte[] payload)
    {
        var box = new byte[8 + payload.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(0, 4), (uint)box.Length);
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        payload.CopyTo(box, 8);
        return box;
    }

    private static byte[] BuildMp4WithCodec(string fourCc)
    {
        var sampleEntry = MakeBox(fourCc, new byte[16]);
        var stsdPayload = new byte[8 + sampleEntry.Length];
        stsdPayload[7] = 1; // entry_count = 1
        sampleEntry.CopyTo(stsdPayload, 8);

        var stbl = MakeBox("stbl", MakeBox("stsd", stsdPayload));
        var minf = MakeBox("minf", stbl);
        var mdia = MakeBox("mdia", minf);
        var trak = MakeBox("trak", mdia);
        var moov = MakeBox("moov", trak);
        var ftyp = MakeBox("ftyp", "isom\0\0\0\0"u8.ToArray());

        var mp4 = new byte[ftyp.Length + moov.Length];
        ftyp.CopyTo(mp4, 0);
        moov.CopyTo(mp4, ftyp.Length);
        return mp4;
    }

    [Theory]
    [InlineData("hvc1", "HEVC (H.265)", true)]
    [InlineData("hev1", "HEVC (H.265)", true)]
    [InlineData("avc1", "H.264 (AVC)", false)]
    [InlineData("av01", "AV1", true)]
    [InlineData("vp09", "VP9/VP8", true)]
    public void Inspects_mp4_video_codec_from_stsd(string fourCc, string expectedName, bool requiresExt)
    {
        using var ms = new MemoryStream(BuildMp4WithCodec(fourCc));
        var info = VideoCodecProbe.Inspect(ms);
        Assert.NotNull(info);
        Assert.Equal(expectedName, info.Name);
        Assert.Equal(requiresExt, info.LikelyRequiresExtension);
    }

    [Fact]
    public void Inspects_ebml_mkv_hevc_codec_id()
    {
        var codecBytes = "V_MPEGH/ISO/HEVC"u8.ToArray();
        var ebml = new byte[8 + codecBytes.Length];
        ebml[0] = 0x1A; ebml[1] = 0x45; ebml[2] = 0xDF; ebml[3] = 0xA3;
        ebml[4] = 0x86;
        ebml[5] = (byte)(0x80 | codecBytes.Length);
        codecBytes.CopyTo(ebml, 6);

        using var ms = new MemoryStream(ebml);
        var info = VideoCodecProbe.Inspect(ms);
        Assert.NotNull(info);
        Assert.Equal("HEVC (H.265)", info.Name);
        Assert.True(info.LikelyRequiresExtension);
    }
}

public sealed class WebWallpaperSecurityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aetherwall-web-tests-" + Guid.NewGuid().ToString("N"));

    public WebWallpaperSecurityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string CreateAwp(string name, params (string EntryName, byte[] Content, int ExternalAttributes)[] entries)
    {
        var path = Path.Combine(_dir, name);
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var (entryName, content, extAttr) in entries)
        {
            var entry = zip.CreateEntry(entryName, System.IO.Compression.CompressionLevel.Optimal);
            if (extAttr != 0)
            {
                entry.ExternalAttributes = extAttr;
            }

            using var s = entry.Open();
            s.Write(content);
        }

        return path;
    }

    private static byte[] Utf8(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    [Fact]
    public void Valid_awp_package_extracts_cleanly_and_exposes_manifest_and_preview()
    {
        var manifest = """
            {
              "Schema": 1,
              "Id": "starfield",
              "Type": "web",
              "Title": "Starfield",
              "Author": "Aether",
              "Entry": "index.html",
              "Preview": "preview.png",
              "Permissions": ["network:https://api.example.com", "audio"]
            }
            """;
        var awp = CreateAwp("valid.awp",
            ("aetherwall.json", Utf8(manifest), 0),
            ("index.html", Utf8("<html><body>ok</body></html>"), 0),
            ("preview.png", [1, 2, 3, 4], 0));

        var result = AwpPackage.ExtractAndValidate(awp, Path.Combine(_dir, "packages"));
        Assert.True(result.Ok, result.Error);
        Assert.NotNull(result.Package);
        Assert.Equal("starfield", result.Package.Id);
        Assert.Equal("index.html", result.Package.EntryRelativePath);
        Assert.NotNull(result.Package.PreviewPath);
        Assert.True(File.Exists(result.Package.PreviewPath));
    }

    [Theory]
    [InlineData("../../evil.txt")]
    [InlineData("sub/../../escape.html")]
    [InlineData("/absolute.html")]
    [InlineData("C:\\windows\\evil.dll")]
    [InlineData("index.html:hiddenstream")]
    public void Malicious_path_traversal_and_ads_packages_are_rejected(string badPath)
    {
        var manifest = """{"Schema":1,"Type":"web","Entry":"index.html"}""";
        var awp = CreateAwp("evil-" + Guid.NewGuid().ToString("N") + ".awp",
            ("aetherwall.json", Utf8(manifest), 0),
            ("index.html", Utf8("<html></html>"), 0),
            (badPath, Utf8("pwned"), 0));

        var result = AwpPackage.ExtractAndValidate(awp, Path.Combine(_dir, "packages"));
        Assert.False(result.Ok);
    }

    [Fact]
    public void A_package_in_use_by_another_program_is_reported_instead_of_throwing()
    {
        var awp = CreateAwp("ocupado.awp", ("index.html", Utf8("<html></html>"), 0));
        using var busy = new FileStream(awp, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = AwpPackage.ExtractAndValidate(awp, Path.Combine(_dir, "packages"));

        Assert.False(result.Ok);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void Symlink_entry_inside_awp_is_rejected()
    {
        var manifest = """{"Schema":1,"Type":"web","Entry":"index.html"}""";
        var symlinkAttr = 0xA1FF << 16; // Unix S_IFLNK
        var awp = CreateAwp("symlink.awp",
            ("aetherwall.json", Utf8(manifest), 0),
            ("index.html", Utf8("/etc/passwd"), symlinkAttr));

        var result = AwpPackage.ExtractAndValidate(awp, Path.Combine(_dir, "packages"));
        Assert.False(result.Ok);
    }

    [Fact]
    public void Zip_bomb_exceeding_compression_ratio_is_rejected()
    {
        var manifest = """{"Schema":1,"Type":"web","Entry":"index.html"}""";
        // 2 MB of zeros compresses to ~2 KB => ratio ~1000x (> 50x limit).
        var bomb = new byte[2 * 1024 * 1024];
        var awp = CreateAwp("bomb.awp",
            ("aetherwall.json", Utf8(manifest), 0),
            ("index.html", Utf8("<html></html>"), 0),
            ("payload.bin", bomb, 0));

        var result = AwpPackage.ExtractAndValidate(awp, Path.Combine(_dir, "packages"));
        Assert.False(result.Ok);
    }

    [Fact]
    public void File_count_bomb_is_rejected()
    {
        var entries = new List<(string, byte[], int)>
        {
            ("aetherwall.json", Utf8("""{"Schema":1,"Type":"web","Entry":"index.html"}"""), 0),
            ("index.html", Utf8("<html></html>"), 0),
        };
        for (var i = 0; i < AwpPackage.MaxFileCount; i++)
        {
            entries.Add(($"f{i}.txt", [0], 0));
        }

        var awp = CreateAwp("many.awp", [.. entries]);
        var result = AwpPackage.ExtractAndValidate(awp, Path.Combine(_dir, "packages"));
        Assert.False(result.Ok);
    }

    [Theory]
    [InlineData("network:http://insecure.example")]
    [InlineData("network:https://*")]
    [InlineData("network:https://a.com/path")]
    [InlineData("exec")]
    [InlineData("file:///C:/")]
    public void Disallowed_or_malformed_permissions_are_rejected(string badPermission)
    {
        var manifest = "{\"Schema\":1,\"Type\":\"web\",\"Entry\":\"index.html\",\"Permissions\":[\"" + badPermission + "\"]}";
        var awp = CreateAwp("perm-" + Guid.NewGuid().ToString("N") + ".awp",
            ("aetherwall.json", Utf8(manifest), 0),
            ("index.html", Utf8("<html></html>"), 0));

        var result = AwpPackage.ExtractAndValidate(awp, Path.Combine(_dir, "packages"));
        Assert.False(result.Ok);
    }

    [Fact]
    public void Web_security_policy_blocks_external_navigation_and_unapproved_fetch()
    {
        var host = WebSecurityPolicy.VirtualHostFor("demo-01");
        Assert.Equal("demo-01.wallpaper.aetherwall.local", host);

        // Navigation: only virtual HTTPS origin is allowed.
        Assert.True(WebSecurityPolicy.IsNavigationAllowed(new Uri($"https://{host}/index.html"), host));
        Assert.False(WebSecurityPolicy.IsNavigationAllowed(new Uri("https://evil.example/phish"), host));
        Assert.False(WebSecurityPolicy.IsNavigationAllowed(new Uri($"http://{host}/index.html"), host));
        Assert.False(WebSecurityPolicy.IsNavigationAllowed(new Uri("file:///C:/Windows/win.ini"), host));
        Assert.False(WebSecurityPolicy.IsNavigationAllowed(new Uri("javascript:alert(1)"), host));

        // Resource requests: blocked by default, allowed only for approved HTTPS hosts.
        Assert.False(WebSecurityPolicy.IsResourceRequestAllowed(new Uri("https://tracker.example/ping"), host, []));
        Assert.True(WebSecurityPolicy.IsResourceRequestAllowed(new Uri($"https://{host}/app.js"), host, []));
        Assert.True(WebSecurityPolicy.IsResourceRequestAllowed(new Uri("data:image/png;base64,AAAA"), host, []));

        var perms = new[] { "network:https://api.weather.example" };
        Assert.True(WebSecurityPolicy.IsResourceRequestAllowed(new Uri("https://api.weather.example/v1"), host, perms));
        Assert.False(WebSecurityPolicy.IsResourceRequestAllowed(new Uri("http://api.weather.example/v1"), host, perms));
        Assert.False(WebSecurityPolicy.IsResourceRequestAllowed(new Uri("https://other.example/v1"), host, perms));
    }
}

public sealed class WebHardeningTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aetherwall-hard-" + Guid.NewGuid().ToString("N"));

    public WebHardeningTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("starfield", true)]
    [InlineData("demo_01-b", true)]
    [InlineData("..", false)]
    [InlineData("../../x", false)]
    [InlineData("C:\\temp\\x", false)]
    [InlineData("con", false)]
    [InlineData("LPT1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_harmless_ids_are_accepted(string? id, bool expected) => Assert.Equal(expected, AwpPackage.IsSafeId(id));

    [Fact]
    public void A_package_with_a_traversal_id_falls_back_to_its_hash()
    {
        var path = Path.Combine(_dir, "bad.awp");
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        {
            foreach (var (name, text) in new[] { ("aetherwall.json", """{"Schema":1,"Id":"..\\..\\evil","Type":"web","Entry":"index.html","Permissions":null}"""), ("index.html", "<html></html>") })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        var result = AwpPackage.Resolve(path, Path.Combine(_dir, "packages"));

        Assert.True(result.Ok, result.Error);
        Assert.Equal(result.Package!.ContentHash[..16], result.Package.Id);
    }

    [Fact]
    public void A_loose_html_file_is_isolated_from_its_folder()
    {
        var html = Path.Combine(_dir, "page.html");
        File.WriteAllText(html, "<html>hola</html>");
        File.WriteAllText(Path.Combine(_dir, "secreto.txt"), "privado");

        var result = AwpPackage.Resolve(html, Path.Combine(_dir, "packages"));

        Assert.True(result.Ok, result.Error);
        Assert.Equal("index.html", Assert.Single(Directory.GetFiles(result.Package!.RootDir).Select(Path.GetFileName)));
        Assert.Equal([WebPermissions.Audio], result.Package.Manifest.Permissions);
    }

    [Fact]
    public void Approval_stops_counting_when_the_file_changes()
    {
        var html = Path.Combine(_dir, "page.html");
        File.WriteAllText(html, "uno");
        var state = new AppState();
        state.ApprovedWebWallpapers.Add(html); // formato antiguo: ya no basta
        Assert.False(state.IsWebApproved(html, AwpPackage.TryGetContentHash(html)));

        state.ApproveWeb(html, AwpPackage.TryGetContentHash(html)!);
        Assert.True(state.IsWebApproved(html, AwpPackage.TryGetContentHash(html)));
        Assert.Single(state.ApprovedWebWallpapers);

        File.WriteAllText(html, "dos");
        Assert.False(state.IsWebApproved(html, AwpPackage.TryGetContentHash(html)));
    }

    [Fact]
    public void Chromium_resolves_only_the_virtual_origin_and_approved_hosts()
    {
        var args = WebSecurityPolicy.BuildBrowserArguments("demo.wallpaper.aetherwall.local", ["audio", "network:https://api.example.com"]);

        Assert.Contains("--host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE demo.wallpaper.aetherwall.local , EXCLUDE api.example.com\"", args);
        Assert.Contains("disable_non_proxied_udp", args);
    }
}

public sealed class SlideshowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aetherwall-slide-" + Guid.NewGuid().ToString("N"));

    public SlideshowTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Touch(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, name);
        return path;
    }

    [Fact]
    public void Goes_in_order_and_wraps_around()
    {
        string[] items = ["a", "b", "c"];
        Assert.Equal("b", Slideshow.Next(items, "a", false, new Random(1)));
        Assert.Equal("a", Slideshow.Next(items, "c", false, new Random(1)));
        Assert.Equal("a", Slideshow.Next(items, "otro", false, new Random(1)));
        Assert.Null(Slideshow.Next(["a"], "a", false, new Random(1)));
        Assert.Null(Slideshow.Next([], "a", true, new Random(1)));
    }

    [Fact]
    public void Shuffle_never_repeats_the_current_one()
    {
        var random = new Random(7);
        for (var i = 0; i < 100; i++)
        {
            Assert.NotEqual("b", Slideshow.Next(["a", "b", "c"], "b", true, random));
        }
    }

    [Fact]
    public void Candidates_respect_source_existence_and_web_approval()
    {
        var library = new Library(Stores.Library(Path.Combine(_dir, "library.json")));
        var a = library.Add(Touch("a.png"), out _)!;
        library.Add(Touch("b.png"), out _);
        library.Add(Path.Combine(_dir, "borrado.png"), out _);
        var web = library.Add(Touch("c.html"), out _)!;
        library.SetFavorite(a.Id, true);
        var state = new AppState();

        Assert.Equal(2, Slideshow.Candidates(library, state).Count);
        state.ApproveWeb(web.Path, AwpPackage.TryGetContentHash(web.Path)!);
        Assert.Equal(3, Slideshow.Candidates(library, state).Count);
        state.SlideshowSource = Slideshow.Favorites;
        Assert.Equal(a.Path, Assert.Single(Slideshow.Candidates(library, state)));
    }

    [Fact]
    public void A_deleted_collection_does_not_stop_the_rotation()
    {
        var library = new Library(new SqliteLibraryStore(Path.Combine(_dir, "library.db")));
        var a = library.Add(Touch("a.png"), out _)!;
        library.Add(Touch("b.png"), out _);
        var collection = library.CreateCollection("Anime")!;
        library.AddToCollection(collection.Id, a.Id);
        var state = new AppState { SlideshowSource = collection.Id };
        Assert.Equal(a.Path, Assert.Single(Slideshow.Candidates(library, state)));

        library.DeleteCollection(collection.Id);

        Assert.Equal(2, Slideshow.Candidates(library, state).Count);
    }

    [Fact]
    public void Screens_showing_the_same_wallpaper_stay_together()
    {
        var state = new AppState { SlideshowShuffle = true };
        state.Assignments["uno"] = "a";
        state.Assignments["dos"] = "a";

        Assert.True(Slideshow.Advance(state, ["a", "b", "c", "d"], new Random(3)));
        Assert.Equal(state.Assignments["uno"], state.Assignments["dos"]);
        Assert.NotEqual("a", state.Assignments["uno"]);
    }

    [Theory]
    [InlineData("v.mp4", 10, true)]
    [InlineData("anim.gif", 10, true)]
    [InlineData("foto.jpg", 10, false)]
    [InlineData("foto.jpg", 900_000, true)]
    [InlineData("vacio.mp4", 0, false)]
    [InlineData("doc.pdf", 900_000, false)]
    public void Downloads_worth_suggesting(string name, long bytes, bool expected) =>
        Assert.Equal(expected, DownloadFilter.IsCandidate(name, bytes));
}

public sealed class UpdateConfigTests
{
    [Fact]
    public void Pause_is_debounced_but_resume_is_immediate()
    {
        var tracker = new DeepSuspendTracker();
        var delay = TimeSpan.FromMilliseconds(700);
        var never = TimeSpan.FromSeconds(-1);

        // A short flap (pause wanted, then not) never pauses the player.
        Assert.Equal(MonitorPowerState.Running, tracker.Update(true, TimeSpan.FromMilliseconds(0), never, delay));
        Assert.Equal(MonitorPowerState.Running, tracker.Update(true, TimeSpan.FromMilliseconds(300), never, delay));
        Assert.Equal(MonitorPowerState.Running, tracker.Update(false, TimeSpan.FromMilliseconds(400), never, delay));

        // A steady request pauses once the delay has passed.
        Assert.Equal(MonitorPowerState.Running, tracker.Update(true, TimeSpan.FromMilliseconds(500), never, delay));
        Assert.Equal(MonitorPowerState.Paused, tracker.Update(true, TimeSpan.FromMilliseconds(1300), never, delay));

        // Resuming is immediate.
        Assert.Equal(MonitorPowerState.Running, tracker.Update(false, TimeSpan.FromMilliseconds(1301), never, delay));
    }

    [Fact]
    public void Defaults_to_github_repository_feed_without_token()
    {
        var spec = UpdateConfig.Resolve(_ => null);

        Assert.Equal(UpdateSourceKind.GitHub, spec.Kind);
        Assert.Equal(UpdateConfig.DefaultRepositoryUrl, spec.Location);
        Assert.Null(spec.AccessToken);
        Assert.False(spec.IncludePrereleases);
    }

    [Fact]
    public void Uses_github_token_when_environment_variable_is_set()
    {
        var spec = UpdateConfig.Resolve(name => name == UpdateConfig.GitHubTokenEnvVar ? "ghp_test_token" : null);

        Assert.Equal(UpdateSourceKind.GitHub, spec.Kind);
        Assert.Equal("ghp_test_token", spec.AccessToken);
    }

    [Fact]
    public void Override_url_resolves_http_and_local_directory_sources()
    {
        var httpSpec = UpdateConfig.Resolve(name => name == UpdateConfig.UpdateUrlEnvVar ? "https://updates.example/aetherwall" : null);
        Assert.Equal(UpdateSourceKind.Url, httpSpec.Kind);
        Assert.Equal("https://updates.example/aetherwall", httpSpec.Location);

        var localSpec = UpdateConfig.Resolve(name => name == UpdateConfig.UpdateUrlEnvVar ? @"C:\packages\aetherwall" : null);
        Assert.Equal(UpdateSourceKind.LocalDirectory, localSpec.Kind);
        Assert.Equal(@"C:\packages\aetherwall", localSpec.Location);
    }

    [Fact]
    public void Volume_defaults_to_35_and_persists_in_state_json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aetherwall-vol-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonStore<AppState>(Path.Combine(dir, "state.json"), CoreJsonContext.Default.AppState);
            Assert.Equal(35, store.Load().Volume);

            var state = new AppState { Volume = 20, Muted = false };
            store.Save(state);

            var loaded = store.Load();
            Assert.Equal(20, loaded.Volume);
            Assert.False(loaded.Muted);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("0.1.0-alpha+16f68331c17b", "v0.1.0-alpha")]
    [InlineData("1.0.0+abcdef", "v1.0.0")]
    [InlineData("v0.2.0", "v0.2.0")]
    [InlineData(null, "v0.1.0")]
    public void Formats_display_version_without_build_metadata(string? info, string expected)
    {
        var formatted = UpdateConfig.FormatDisplayVersion(info, new Version(0, 1, 0, 0));
        Assert.Equal(expected, formatted);
    }

    [Theory]
    [InlineData("v0.2.0-alpha", "v0.1.0-alpha", true)]
    [InlineData("v0.2.0", "v0.2.0-alpha", true)]
    [InlineData("v0.2.0-beta", "v0.2.0-alpha", true)]
    [InlineData("v0.1.0-alpha", "v0.1.0-alpha", false)]
    [InlineData("v0.1.0-alpha", "v0.2.0-alpha", false)]
    [InlineData("v0.2.0-alpha", "v0.2.0", false)]
    [InlineData("v1.0.0-alpha.10", "1.0.0-alpha.9", true)]
    [InlineData("v1.0.0-alpha.9", "1.0.0-alpha.10", false)]
    [InlineData("v1.0.0-beta", "1.0.0-alpha.3", true)]
    public void Compares_semver_tags_correctly(string candidate, string current, bool expectedNewer)
    {
        Assert.Equal(expectedNewer, UpdateConfig.IsNewerVersion(candidate, current));
    }
}
