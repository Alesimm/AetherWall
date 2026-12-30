using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using AetherWall.Core;
using AetherWall.Engine;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;

namespace AetherWall.App;

public sealed partial class MainWindow : Window, IDisposable
{
    public const string WindowTitle = "AetherWall";

    private static readonly Choice<PauseMode>[] PauseChoices =
    [
        new("Cuando las ventanas tapan el escritorio", PauseMode.Covered),
        new("Solo a pantalla completa (juegos, vídeos)", PauseMode.Fullscreen),
        new("Nunca", PauseMode.Never),
    ];

    private static readonly Choice<FitMode>[] FitChoices =
    [
        new("Rellenar (recorta lo que sobra)", FitMode.Fill),
        new("Ajustar (completo, con bandas)", FitMode.Fit),
        new("Estirar", FitMode.Stretch),
        new("Centrar (tamaño original)", FitMode.Center),
    ];

    private const string TranslucentTbPackageFamily = "28017CharlesMilette.TranslucentTB_v826wp6bftszj";
    private const string TranslucentTbAppId = TranslucentTbPackageFamily + "!TranslucentTB";
    private const string TranslucentTbStoreUri = "ms-windows-store://pdp/?ProductId=9PF4KZ2VN4W9";
    private const string TranslucentTbStoreWebUrl = "https://apps.microsoft.com/detail/9pf4kz2vn4w9";

    private static readonly Choice<PerformanceProfile>[] ProfileChoices =
    [
        new("Eco (suspensión profunda tras 1 min)", PerformanceProfile.Eco),
        new("Equilibrado (recomendado · tras 5 min)", PerformanceProfile.Balanced),
        new("Alto rendimiento (sin suspensión profunda)", PerformanceProfile.HighPerformance),
    ];

    private static readonly Choice<string?>[] DiscoverProviderChoices =
    [
        new("Todas las fuentes", null),
        new("Incluidos", "included"),
        new("Workshop", "workshop"),
        new("Pixabay", "pixabay"),
        new("Wallhaven", "wallhaven"),
    ];

    private static readonly Choice<int>[] SlideshowIntervalChoices =
        [.. Slideshow.IntervalChoices.Select(m => new Choice<int>(m switch
        {
            0 => "Desactivada",
            60 => "Cada hora",
            180 => "Cada 3 horas",
            _ => $"Cada {m} minutos",
        }, m))];

    private static readonly Choice<int>[] TransitionChoices =
    [
        new("Sin fundido", 0),
        new("Rápida (0,5 s)", 500),
        new("Suave (1 s)", 1000),
        new("Lenta (2 s)", 2000),
    ];

    private static readonly Choice<ContentMediaFilter>[] DiscoverFilterChoices =
    [
        new("Todo", ContentMediaFilter.All),
        new("Imágenes", ContentMediaFilter.Images),
        new("Animados", ContentMediaFilter.Animated),
    ];

    private readonly List<WallpaperItem> _all = [];
    private readonly ObservableCollection<WallpaperItem> _items = [];
    private readonly ObservableCollection<DiscoverSection> _discoverSections = [];
    private readonly HttpClient _contentHttp = ContentHttp.CreateClient();
    private readonly ContentAggregator _aggregator;
    private readonly WallpaperDownloader _downloader;
    private readonly JsonStore<EngineStatus> _statusStore = Stores.Status();
    private readonly Library _library = Library.OpenDefault();
    private readonly JsonStore<AppState> _stateStore = Stores.State();
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    private const int HoverPreviewWidth = 480;
    private const int HoverPreviewHeight = 270;

    private readonly DispatcherTimer _hoverPreviewTimer = new() { Interval = TimeSpan.FromMilliseconds(550) };
    private readonly DispatcherTimer _volumeDebounceTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private int _pendingVolume = 35;
    private readonly UpdateService _updates = new();
    private CancellationTokenSource? _discoverCts;
    private sealed record HoverPreviewRequest(
        string Title,
        string Subtitle,
        WallpaperKind Kind,
        ImageSource? Poster,
        string? HighResImageUri,
        string? AnimatedSource,
        bool IsAnimatedImage);

    private HoverPreviewRequest? _pendingPreview;
    private HoverPreviewRequest? _activePreview;
    private MpvPreviewSession? _hoverPreviewSession;
    private WriteableBitmap? _hoverPreviewBitmap;
    private byte[]? _hoverPreviewBytes;
    private Storyboard? _hoverPreviewStoryboard;
    private bool _welcomePlayed;
    private FileSystemWatcher? _downloadsWatcher;
    private string? _detectedDownloadPath;
    private string _activeDiscoverCategory = "popular";
    private bool _discoverLoadedOnce;
    private bool _syncingDiscoverFilters;
    private UpdateCheckResult? _pendingUpdate;
    private string? _lastPromptedUpdateVersion;
    private string? _lastEngineErrorMessage;
    private Action? _modalPrimaryAction;
    private bool _modalShowsUpdate;
    private bool _pointerOverSidebar;
    private Storyboard? _sidebarStoryboard;
    private Storyboard? _modalStoryboard;
    private string _activeFilter = "all";
    private bool _showingSettings;
    private bool _showingDiscover;
    private bool _manualPaused;
    private bool _checkingOrUpdating;
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private AppState _state;
    private WallpaperItem? _menuItem;
    private bool _loadingOptions;
    private bool _refreshingStatus;
    private bool _dialogOpen;
    private DateTime _stateStamp;
    private int _discoverPage = 1;
    private string _discoverTerm = "popular";
    private readonly SolidColorBrush _runningBrush = new(ColorHelper.FromArgb(255, 74, 222, 128));
    private readonly SolidColorBrush _idleBrush = new(ColorHelper.FromArgb(255, 134, 138, 148));

    public MainWindow()
    {
        InitializeComponent();
        Title = WindowTitle;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ConfigureWindow();

        _aggregator = new ContentAggregator(
        [
            new BuiltInShaderProvider(),
            new WorkshopCatalogProvider(_contentHttp),
            new PixabayProvider(_contentHttp, () => _state?.PixabayApiKey),
            new WallhavenProvider(_contentHttp),
        ]);
        _downloader = new WallpaperDownloader(_contentHttp);

        _state = _stateStore.Load();
        LoadBrandLogo();
        Gallery.ItemsSource = _items;
        DiscoverGrid.ItemsSource = new CollectionViewSource { IsSourceGrouped = true, Source = _discoverSections }.View;
        BuildExternalSiteButtons();
        _syncingDiscoverFilters = true;
        DiscoverProviderBox.ItemsSource = DiscoverProviderChoices;
        DiscoverProviderBox.SelectedIndex = 0;
        DiscoverFilterBox.ItemsSource = DiscoverFilterChoices;
        DiscoverFilterBox.SelectedIndex = 0;
        _syncingDiscoverFilters = false;
        UpdateDiscoverChipVisuals();
        VersionText.Text = UpdateService.CurrentVersion;
        SettingsModeText.Text = _updates.IsInstalled ? "Instalado" : "Modo portable";
        UpdateStatusText.Text = $"{UpdateService.CurrentVersion} · Comprobando actualizaciones...";

        PauseBox.ItemsSource = PauseChoices;
        FitBox.ItemsSource = FitChoices;
        ProfileBox.ItemsSource = ProfileChoices;

        SlideshowIntervalBox.ItemsSource = SlideshowIntervalChoices;
        TransitionBox.ItemsSource = TransitionChoices;
        _stateStamp = StateFileStamp();

        RefreshMonitors(force: true);
        RefreshCollectionFilter(selectedCollectionId: null);
        SyncOptionsFromState();
        UpdateNavVisuals();

        foreach (var item in _library.Items)
        {
            AddCard(item);
        }

        RefreshView();

        // Opening the app brings back the wallpapers chosen last time.
        if (_state.Assignments.Count > 0)
        {
            EnsureEngine();
        }

        _statusTimer.Tick += async (_, _) => await RefreshStatusAsync();
        _statusTimer.Start();

        _updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync(silent: true);
        _updateTimer.Start();

        _hoverPreviewTimer.Tick += (_, _) => StartActiveHoverPreview();
        _volumeDebounceTimer.Tick += (_, _) => FlushPendingVolume();

        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated)
            {
                StopHoverPreview();
            }
        };

        Closed += (_, _) => Dispose();

        StartDownloadsWatcher();
        _ = CheckForUpdatesAsync(silent: true);
    }

    public void Dispose()
    {
        _statusTimer.Stop();
        _updateTimer.Stop();
        _volumeDebounceTimer.Stop();
        _hoverPreviewTimer.Stop();
        _downloadsWatcher?.Dispose();
        _downloadsWatcher = null;
        _discoverCts?.Cancel();
        foreach (var card in _discoverSections.SelectMany(g => g))
        {
            card.DownloadCts?.Cancel();
        }

        StopHoverPreview();
    }

    private MonitorInfo? SelectedSingleMonitor =>
        TargetBox.SelectedItem is TargetOption { Monitor: { } monitor } ? monitor : null;

    private IEnumerable<MonitorInfo> SelectedMonitors =>
        SelectedSingleMonitor is { } monitor ? [monitor] : _monitors;

    private string? SelectedCollectionId =>
        (CollectionBox.SelectedItem as Choice<string?>)?.Value;

    // ---- window ---------------------------------------------------------------------------

    /// <summary>The sidebar logo is read from the app folder (the app is unpackaged, so ms-appx is not reliable).</summary>
    private void LoadBrandLogo()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "AetherWallMark.png");
        if (File.Exists(path))
        {
            var logo = new BitmapImage(new Uri(path));
            RailLogo.Source = logo;
            SplashLogo.Source = logo;
        }
    }

    private void OnWelcomeSplashLoaded(object sender, RoutedEventArgs e)
    {
        if (_welcomePlayed)
        {
            return;
        }

        _welcomePlayed = true;
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            RemoveWelcomeSplash();
            return;
        }

        PlayWelcomeSplash();
    }

    private void PlayWelcomeSplash()
    {
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var easeInOut = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var sb = new Storyboard();

        // Resplandor coral suave
        AddAnim(sb, SplashGlow, "Opacity", 0, 1, 0, 420, easeOut);
        AddAnim(sb, SplashGlowScale, "ScaleX", 0.82, 1.06, 0, 950, easeOut);
        AddAnim(sb, SplashGlowScale, "ScaleY", 0.82, 1.06, 0, 950, easeOut);

        // Anillo exterior expandiéndose
        var ringOpacity = new DoubleAnimationUsingKeyFrames();
        ringOpacity.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(100), Value = 0 });
        ringOpacity.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(420), Value = 0.9, EasingFunction = easeOut });
        ringOpacity.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(930), Value = 0, EasingFunction = easeInOut });
        Storyboard.SetTarget(ringOpacity, SplashRing);
        Storyboard.SetTargetProperty(ringOpacity, "Opacity");
        sb.Children.Add(ringOpacity);
        AddAnim(sb, SplashRingScale, "ScaleX", 0.85, 1.24, 100, 820, easeOut);
        AddAnim(sb, SplashRingScale, "ScaleY", 0.85, 1.24, 100, 820, easeOut);

        // Logo apareciendo con ligero zoom
        AddAnim(sb, SplashLogo, "Opacity", 0, 1, 40, 380, easeOut);
        AddAnim(sb, SplashLogoScale, "ScaleX", 0.8, 1.0, 40, 480, easeOut);
        AddAnim(sb, SplashLogoScale, "ScaleY", 0.8, 1.0, 40, 480, easeOut);

        // Título y subtítulo deslizando hacia arriba
        AddAnim(sb, SplashTextPanel, "Opacity", 0, 1, 180, 360, easeOut);
        AddAnim(sb, SplashTextShift, "Y", 12, 0, 180, 420, easeOut);

        // Barra inferior coral llenándose
        AddAnim(sb, SplashBarScale, "ScaleX", 0, 1, 160, 760, easeInOut);

        // Salida suave revelando la app
        AddAnim(sb, WelcomeSplashOverlay, "Opacity", 1, 0, 1020, 320, easeInOut);

        sb.Completed += (_, _) => RemoveWelcomeSplash();
        sb.Begin();
    }

    private void RemoveWelcomeSplash()
    {
        WelcomeSplashOverlay.Visibility = Visibility.Collapsed;
        Root.Children.Remove(WelcomeSplashOverlay); // libera sus elementos: no vuelve a usarse
    }

    private static void AddAnim(
        Storyboard sb,
        DependencyObject target,
        string property,
        double from,
        double to,
        int beginMs,
        int durationMs,
        EasingFunctionBase easing)
    {
        var anim = new DoubleAnimation
        {
            From = from,
            To = to,
            BeginTime = TimeSpan.FromMilliseconds(beginMs),
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = easing,
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, property);
        sb.Children.Add(anim);
    }

    private void ConfigureWindow()
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.TitleBar.ButtonForegroundColor = Colors.White;

        var (width, height) = ((int)(1180 * scale), (int)(760 * scale));
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            area.X + ((area.Width - width) / 2), area.Y + ((area.Height - height) / 2), width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(760 * scale);
            presenter.PreferredMinimumHeight = (int)(480 * scale);
        }

        // Window/taskbar icon straight from the exe: no loose .ico file to ship.
        if (Environment.ProcessPath is { } exe && ExtractIconExW(exe, 0, out var large, out var small, 1) > 0 && large != 0)
        {
            AppWindow.SetIcon(Win32Interop.GetIconIdFromIcon(large));
            if (small != 0)
            {
                DestroyIcon(small);
            }
        }
    }

    // ---- monitors -------------------------------------------------------------------------

    private void RefreshMonitors(bool force = false)
    {
        var current = Monitors.Enumerate();
        if (!force && MonitorsEqual(_monitors, current))
        {
            return;
        }

        var previousId = SelectedSingleMonitor?.Id;
        _monitors = current;

        var targets = new List<TargetOption>();
        if (_monitors.Count > 1)
        {
            targets.Add(new TargetOption("Todas las pantallas", null));
        }

        targets.AddRange(_monitors.Select(m => new TargetOption(
            $"Pantalla {m.ShortName} · {m.Bounds.Width}×{m.Bounds.Height}{(m.IsPrimary ? " · principal" : string.Empty)}", m)));

        _loadingOptions = true;
        TargetBox.ItemsSource = targets;
        var match = previousId is not null
            ? targets.FindIndex(t => string.Equals(t.Monitor?.Id, previousId, StringComparison.OrdinalIgnoreCase))
            : -1;
        TargetBox.SelectedIndex = match >= 0 ? match : (targets.Count > 0 ? 0 : -1);
        _loadingOptions = false;

        SyncOptionsFromState();
        if (!force)
        {
            RefreshView(); // se conectó o desconectó una pantalla: cambia lo que está en uso
        }
    }

    private static bool MonitorsEqual(IReadOnlyList<MonitorInfo> a, IReadOnlyList<MonitorInfo> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i].Id, b[i].Id, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(a[i].DeviceName, b[i].DeviceName, StringComparison.OrdinalIgnoreCase)
                || a[i].Bounds != b[i].Bounds
                || a[i].IsPrimary != b[i].IsPrimary)
            {
                return false;
            }
        }

        return true;
    }

    private void OnTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingOptions)
        {
            return;
        }

        SyncOptionsFromState();
    }

    private void SyncOptionsFromState()
    {
        _loadingOptions = true;
        SoundSwitch.IsOn = !_state.Muted;
        var vol = Math.Clamp(_state.Volume, 0, 100);
        VolumeSlider.Value = vol;
        VolumeValueText.Text = $"{vol} %";
        VolumeSlider.IsEnabled = !_state.Muted;
        AutostartSwitch.IsOn = ReadAutostart();
        SlideshowIntervalBox.SelectedItem = SlideshowIntervalChoices.FirstOrDefault(c => c.Value == _state.SlideshowMinutes)
            ?? SlideshowIntervalChoices[0];
        TransitionBox.SelectedItem = TransitionChoices.MinBy(c => Math.Abs(c.Value - _state.TransitionMs));
        FillSlideshowSources();
        SlideshowShuffleSwitch.IsOn = _state.SlideshowShuffle;
        if (PixabayKeyBox.FocusState == FocusState.Unfocused)
        {
            PixabayKeyBox.Password = _state.PixabayApiKey ?? string.Empty;
        }
        ProfileBox.SelectedItem = ProfileChoices.First(c => c.Value == _state.Profile);
        RefreshTranslucentTbStatus();

        var monitor = SelectedSingleMonitor;
        ScopeHintText.Text = monitor is null
            ? "Todas las pantallas"
            : $"Pantalla {monitor.ShortName}";
        var pause = monitor is null ? _state.Pause : _state.GetPause(monitor.Id);
        var fit = monitor is null ? _state.Fit : _state.GetFit(monitor.Id);
        PauseBox.SelectedItem = PauseChoices.First(c => c.Value == pause);
        FitBox.SelectedItem = FitChoices.First(c => c.Value == fit);
        _loadingOptions = false;
    }

    /// <summary>Llamar con <see cref="_loadingOptions"/> activo.</summary>
    private void FillSlideshowSources()
    {
        List<Choice<string>> sources =
        [
            new("Toda la biblioteca", Slideshow.All),
            new("Solo favoritos", Slideshow.Favorites),
            .. _library.Collections.Select(c => new Choice<string>($"Colección: {c.Name}", c.Id)),
        ];
        SlideshowSourceBox.ItemsSource = sources;
        SlideshowSourceBox.SelectedItem = sources.FirstOrDefault(c => c.Value == _state.SlideshowSource) ?? sources[0];
    }

    // ---- library --------------------------------------------------------------------------

    private void AddCard(LibraryItem item)
    {
        var card = new WallpaperItem(item);
        _all.Add(card);
        _ = LoadThumbnailAsync(card);
    }

    private static async Task LoadThumbnailAsync(WallpaperItem card)
    {
        try
        {
            var thumbPath = card.Path;
            if (card.Kind == WallpaperKind.Shader)
            {
                var png = await Task.Run(() => ShaderThumbnailer.GetOrCreate(card.Path));
                if (png is not null)
                {
                    card.Thumbnail = new BitmapImage(new Uri(png));
                }

                return;
            }

            if (card.Kind == WallpaperKind.Web)
            {
                // Validar un .awp implica leerlo y descomprimirlo: fuera del hilo de la interfaz.
                var resolved = await Task.Run(() => AwpPackage.Resolve(card.Path));
                if (!resolved.Ok || string.IsNullOrEmpty(resolved.Package?.PreviewPath))
                {
                    return;
                }

                thumbPath = resolved.Package.PreviewPath;
            }

            var file = await StorageFile.GetFileFromPathAsync(thumbPath);
            _ = LoadMediaDimensionsAsync(card, file);
            using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 528, ThumbnailOptions.ResizeThumbnail);
            if (thumbnail is { Type: ThumbnailType.Image })
            {
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(thumbnail);
                card.Thumbnail = bitmap;
                return;
            }

            // Windows Explorer cannot thumbnail codecs it lacks (e.g. HEVC/H.265, AV1, MKV).
            // Fall back to our bundled libmpv software thumbnailer with on-disk PNG cache.
            if (card.Kind == WallpaperKind.Video)
            {
                var cachedPng = await VideoThumbnailer.GetOrCreateAsync(card.Path);
                if (!string.IsNullOrEmpty(cachedPng) && File.Exists(cachedPng))
                {
                    var bitmap = new BitmapImage(new Uri(cachedPng));
                    card.Thumbnail = bitmap;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            Log.Warn($"No thumbnail for '{Path.GetFileName(card.Path)}': {ex.Message}");
        }
    }

    private static async Task LoadMediaDimensionsAsync(WallpaperItem card, StorageFile file)
    {
        try
        {
            uint w = 0;
            uint h = 0;
            if (card.Kind == WallpaperKind.Video)
            {
                var props = await file.Properties.GetVideoPropertiesAsync();
                (w, h) = (props.Width, props.Height);
            }
            else if (card.Kind == WallpaperKind.Image)
            {
                var props = await file.Properties.GetImagePropertiesAsync();
                (w, h) = (props.Width, props.Height);
            }

            if (w > 0 && h > 0)
            {
                card.MetadataText = $"{card.KindLabel}, {w}×{h}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
        }
    }

    private const string SupportedText = "Se aceptan imágenes, vídeos, shaders (.hlsl) y fondos web (.awp/.html).";

    private async Task AddFilesAsync(IEnumerable<string> paths)
    {
        var skipped = 0;
        string? rejectedReason = null;
        var collectionId = SelectedCollectionId;
        foreach (var path in paths.ToList())
        {
            if (MediaFormats.TryGetKind(path, out var kind) && kind == WallpaperKind.Web)
            {
                var check = await Task.Run(() => AwpPackage.Resolve(path));
                if (!check.Ok)
                {
                    skipped++;
                    rejectedReason ??= check.Error;
                    continue;
                }
            }

            var item = _library.Add(path, out var isNew);
            if (item is null)
            {
                skipped++;
                continue;
            }

            if (isNew)
            {
                AddCard(item);
            }

            // También si ya estaba en la biblioteca: se soltó aquí para tenerlo en esta colección.
            if (collectionId is not null)
            {
                _library.AddToCollection(collectionId, item.Id);
            }
        }

        RefreshView();
        if (rejectedReason is not null)
        {
            ShowNotice(rejectedReason);
        }
        else if (skipped > 0)
        {
            ShowNotice(skipped == 1
                ? $"Un archivo no es compatible. {SupportedText}"
                : $"{skipped} archivos no son compatibles. {SupportedText}");
        }
    }

    private async void OnAddClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            foreach (var extension in MediaFormats.AllExtensions)
            {
                picker.FileTypeFilter.Add(extension);
            }

            var files = await picker.PickMultipleFilesAsync();
            await AddFilesAsync(files.Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)));
        }
        catch (COMException ex)
        {
            Log.Error("File picker failed", ex);
            ShowNotice("No se pudo abrir el selector de archivos. Prueba a arrastrar los archivos a la ventana.");
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Añadir a AetherWall";
            e.DragUIOverride.IsGlyphVisible = false;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var deferral = e.GetDeferral();
        try
        {
            var paths = new List<string>();
            foreach (var item in await e.DataView.GetStorageItemsAsync())
            {
                if (item is StorageFolder folder)
                {
                    var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true };
                    paths.AddRange(await Task.Run(() =>
                        Directory.EnumerateFiles(folder.Path, "*", options).Where(p => MediaFormats.TryGetKind(p, out _)).ToList()));
                }
                else if (!string.IsNullOrEmpty(item.Path))
                {
                    paths.Add(item.Path);
                }
            }

            await AddFilesAsync(paths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            Log.Error("Drop failed", ex);
            ShowNotice("No se pudieron leer los archivos arrastrados.");
        }
        finally
        {
            deferral.Complete();
        }
    }

    // ---- collections ----------------------------------------------------------------------

    private void RefreshCollectionFilter(string? selectedCollectionId)
    {
        var choices = new List<Choice<string?>> { new("Todas las colecciones", null) };
        choices.AddRange(_library.Collections.Select(c => new Choice<string?>(c.Name, c.Id)));

        _loadingOptions = true;
        CollectionBox.ItemsSource = choices;
        var index = selectedCollectionId is not null
            ? choices.FindIndex(c => c.Value == selectedCollectionId)
            : 0;
        CollectionBox.SelectedIndex = index >= 0 ? index : 0;
        DeleteCollectionButton.Visibility = SelectedCollectionId is not null ? Visibility.Visible : Visibility.Collapsed;
        FillSlideshowSources();
        _loadingOptions = false;
    }

    private void OnCollectionFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingOptions)
        {
            return;
        }

        DeleteCollectionButton.Visibility = SelectedCollectionId is not null ? Visibility.Visible : Visibility.Collapsed;
        RefreshView();
    }

    private async void OnNewCollectionClick(object sender, RoutedEventArgs e)
    {
        var created = await PromptNewCollectionAsync();
        if (created is not null)
        {
            RefreshCollectionFilter(created.Id);
            RefreshView();
        }
    }

    private void OnDeleteCollectionClick(object sender, RoutedEventArgs e)
    {
        if (SelectedCollectionId is not { } id)
        {
            return;
        }

        var name = (CollectionBox.SelectedItem as Choice<string?>)?.Label;
        ShowModal(
            title: "¿Eliminar colección?",
            message: $"Se eliminará «{name}». Los fondos siguen en la biblioteca.",
            iconGlyph: "\uE74D",
            primaryText: "Eliminar",
            secondaryText: "Cancelar",
            onPrimary: () =>
            {
                CloseModal();
                _library.DeleteCollection(id);
                _state = _stateStore.Load();
                if (_state.SlideshowSource == id)
                {
                    _state.SlideshowSource = Slideshow.All;
                    SaveStateAndNotifyEngine();
                }

                RefreshCollectionFilter(selectedCollectionId: null);
                RefreshView();
            });
    }

    private async Task<WallpaperGroup?> PromptNewCollectionAsync()
    {
        var input = new TextBox { PlaceholderText = "Ej.: Anime, Naturaleza, Minimalista" };
        var dialog = new ContentDialog
        {
            Title = "Nueva colección",
            Content = input,
            PrimaryButtonText = "Crear",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };

        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary)
        {
            return null;
        }

        return _library.CreateCollection(input.Text);
    }

    // ---- applying & settings --------------------------------------------------------------

    private async void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is WallpaperItem item)
        {
            await ApplyAsync(item);
        }
    }

    private async Task ApplyAsync(WallpaperItem item)
    {
        if (!File.Exists(item.Path))
        {
            ShowNotice($"No se encuentra «{Path.GetFileName(item.Path)}». ¿Se movió o se borró?");
            return;
        }

        string? approvedHash = null;
        if (item.Kind == WallpaperKind.Web)
        {
            var resolved = await Task.Run(() => AwpPackage.Resolve(item.Path));
            if (!resolved.Ok || resolved.Package is null)
            {
                ShowNotice(resolved.Error ?? "El fondo web no superó la validación de seguridad.");
                return;
            }

            if (!_stateStore.Load().IsWebApproved(item.Path, resolved.Package.ContentHash)
                && !await PromptWebApprovalAsync(resolved.Package))
            {
                return;
            }

            approvedHash = resolved.Package.ContentHash;
        }

        // Se lee después del diálogo: mientras estaba abierto, la rotación o la bandeja pudieron cambiarlo.
        _state = _stateStore.Load();
        if (approvedHash is not null)
        {
            _state.ApproveWeb(item.Path, approvedHash);
        }

        foreach (var monitor in SelectedMonitors)
        {
            _state.SetAssignment(monitor.Id, monitor.DeviceName, item.Path);
        }

        SaveStateAndNotifyEngine();
        EnsureEngine();
        RefreshView();
    }

    private async Task<bool> PromptWebApprovalAsync(ResolvedWebWallpaper package)
    {
        var title = string.IsNullOrWhiteSpace(package.Manifest.Title) ? package.Id : package.Manifest.Title;
        var authorLine = string.IsNullOrWhiteSpace(package.Manifest.Author) ? string.Empty : $"Autor: {package.Manifest.Author}\n\n";
        var permissionsText = WebPermissions.DescribeForUser(package.Manifest.Permissions);
        var dialog = new ContentDialog
        {
            Title = $"¿Ejecutar fondo web «{title}»?",
            Content = $"{authorLine}Se ejecutará en un proceso WebView2 aislado.\n\nPermisos solicitados:\n{permissionsText}",
            PrimaryButtonText = "Aprobar y aplicar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        return await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <summary>WinUI lanza una excepción si se abren dos diálogos a la vez.</summary>
    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (_dialogOpen)
        {
            return ContentDialogResult.None;
        }

        _dialogOpen = true;
        try
        {
            StopHoverPreview();
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        _state = _stateStore.Load();
        if (SelectedSingleMonitor is { } monitor)
        {
            _state.ClearAssignment(monitor.Id, monitor.DeviceName);
        }
        else
        {
            _state.Assignments.Clear(); // «Todas» incluye las pantallas que ahora están desconectadas
        }

        SaveStateAndNotifyEngine();
        RefreshView();
    }

    private void OnProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingOptions || ProfileBox.SelectedItem is not Choice<PerformanceProfile> choice)
        {
            return;
        }

        _state = _stateStore.Load();
        _state.Profile = choice.Value;
        SaveStateAndNotifyEngine();
    }

    private static bool IsTranslucentTbInstalled()
    {
        var aliasDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft",
            "WindowsApps",
            TranslucentTbPackageFamily);
        return File.Exists(Path.Combine(aliasDir, "ttb.exe")) || Directory.Exists(aliasDir);
    }

    private void RefreshTranslucentTbStatus()
    {
        var installed = IsTranslucentTbInstalled();
        if (installed)
        {
            TranslucentTbStatusText.Text = "Estado: TranslucentTB detectada en tu equipo.";
            OpenTranslucentTbButton.Visibility = Visibility.Visible;
            InstallTranslucentTbButton.Content = "Ver en Microsoft Store";
        }
        else
        {
            TranslucentTbStatusText.Text = "Estado: TranslucentTB no está instalada. Instálala desde Microsoft Store para activar la barra transparente.";
            OpenTranslucentTbButton.Visibility = Visibility.Collapsed;
            InstallTranslucentTbButton.Content = "Instalar desde Microsoft Store";
        }
    }

    private void OnOpenTranslucentTbClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{TranslucentTbAppId}") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warn($"No se pudo abrir TranslucentTB: {ex.Message}");
            ShowNotice("No se pudo abrir TranslucentTB. Prueba a abrirla desde el menú Inicio.");
        }
    }

    private void OnInstallTranslucentTbClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(TranslucentTbStoreUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warn($"No se pudo abrir Microsoft Store ({ex.Message}); abriendo enlace web oficial.");
            OpenUrlOrShowFallback(TranslucentTbStoreWebUrl);
        }
    }

    private string CurrentDiscoverTerm
    {
        get
        {
            var typed = DiscoverSearchBox.Text.Trim();
            if (typed.Length > 0)
            {
                return typed;
            }

            // «Animados» es un filtro, no una palabra que buscar.
            return _activeDiscoverCategory is "" or "animated" ? "popular" : _activeDiscoverCategory;
        }
    }

    private void BuildExternalSiteButtons()
    {
        foreach (var site in ExternalSites.All)
        {
            var button = new Button
            {
                Content = site.Name,
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                CornerRadius = new CornerRadius(8),
                FontSize = 12,
                Background = (Brush)Application.Current.Resources["StudioElevatedBrush"],
                BorderBrush = (Brush)Application.Current.Resources["StudioBorderBrush"],
                Foreground = (Brush)Application.Current.Resources["StudioInkBrush"],
            };
            ToolTipService.SetToolTip(button, site.SearchUrl is null
                ? $"Abre {site.Name} en tu navegador"
                : $"Busca en {site.Name} con tu navegador");
            button.Click += (_, _) => OpenUrlOrShowFallback(site.BuildUrl(CurrentDiscoverTerm));
            (site.Group == ExternalSiteGroup.Fans ? FanSitesPanel : StockSitesPanel).Children.Add(button);
        }

        UpdateExternalSitesTitle();
    }

    private void UpdateExternalSitesTitle()
    {
        var typed = DiscoverSearchBox.Text.Trim();
        var category = DiscoverCategories.FirstOrDefault(c => (string)c.Tag == _activeDiscoverCategory)?.Content as string;
        var term = typed.Length > 0 ? typed : _activeDiscoverCategory is "popular" or "animated" ? null : category;
        ExternalSitesTitle.Text = string.IsNullOrEmpty(term) ? "Más fondos en la web" : $"Buscar «{term}» en la web";
    }

    private void OnDiscoverSearchTextChanged(object sender, TextChangedEventArgs e) => UpdateExternalSitesTitle();

    private void OnGetPixabayKeyClick(object sender, RoutedEventArgs e) => OpenUrlOrShowFallback("https://pixabay.com/api/docs/");

    private async void OnSavePixabayKeyClick(object sender, RoutedEventArgs e)
    {
        var key = PixabayKeyBox.Password.Trim();
        _state = _stateStore.Load();
        _state.PixabayApiKey = key.Length == 0 ? null : key;
        _stateStore.Save(_state);
        _stateStamp = StateFileStamp();
        _discoverLoadedOnce = false; // Descubrir se recarga con la fuente nueva
        if (key.Length == 0)
        {
            PixabayStatusText.Text = "Sin clave: Pixabay no aparece en Descubrir.";
            return;
        }

        PixabaySaveButton.IsEnabled = false;
        PixabayStatusText.Text = "Comprobando la clave...";
        // Carpeta de un solo uso: una respuesta guardada daría por buena una clave incorrecta.
        var probe = Path.Combine(AppPaths.SearchCacheDir, "probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            var result = await new PixabayProvider(_contentHttp, () => key, probe).SearchAsync(new ContentSearchQuery("cars", PageSize: 3));
            PixabayStatusText.Text = result.Warning ?? "Clave guardada y comprobada. Pixabay ya aparece en Descubrir.";
        }
        finally
        {
            PixabaySaveButton.IsEnabled = true;
            try
            {
                if (Directory.Exists(probe))
                {
                    Directory.Delete(probe, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"No se pudo limpiar la prueba de Pixabay: {ex.Message}");
            }
        }
    }

    private void OpenUrlOrShowFallback(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            ShowNotice("El enlace no es válido.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warn($"No se pudo abrir '{uri.Host}': {ex.Message}");
        }

        ShowModal(
            title: "Abrir enlace manualmente",
            message: $"No se pudo abrir el navegador automáticamente. Copia este enlace y ábrelo en tu navegador:\n\n{uri.AbsoluteUri}",
            iconGlyph: "\uE774",
            primaryText: "Copiar enlace",
            secondaryText: "Cerrar",
            onPrimary: () =>
            {
                try
                {
                    var data = new DataPackage();
                    data.SetText(uri.AbsoluteUri);
                    Clipboard.SetContent(data);
                    Clipboard.Flush();
                    CloseModal();
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
                {
                    Log.Warn($"No se pudo copiar el enlace: {ex.Message}");
                }
            });
    }

    private async void OnAddBuiltInShadersClick(object sender, RoutedEventArgs e)
    {
        var shadersDir = Path.Combine(AppContext.BaseDirectory, "catalog", "shaders");
        if (!Directory.Exists(shadersDir))
        {
            ShowNotice("No se encontraron los shaders incluidos.");
            return;
        }

        var files = Directory.EnumerateFiles(shadersDir, "*.hlsl").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
        {
            ShowNotice("No hay shaders HLSL disponibles en esta instalación.");
            return;
        }

        _showingDiscover = false;
        _showingSettings = false;
        _activeFilter = "shaders";
        await AddFilesAsync(files);
        UpdateNavVisuals();
        RefreshView();
    }

    private static string DownloadsFolder()
    {
        // La carpeta real de Descargas, aunque el usuario la haya movido.
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(in id, 0, 0, out var pointer) == 0)
        {
            var path = Marshal.PtrToStringUni(pointer);
            Marshal.FreeCoTaskMem(pointer);
            if (!string.IsNullOrEmpty(path))
            {
                return path;
            }
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    private void StartDownloadsWatcher()
    {
        var downloadsDir = DownloadsFolder();
        if (!Directory.Exists(downloadsDir))
        {
            return;
        }

        try
        {
            _downloadsWatcher = new FileSystemWatcher(downloadsDir)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true,
            };
            _downloadsWatcher.Created += (_, ev) => _ = OnDownloadFileAsync(ev.FullPath);
            _downloadsWatcher.Renamed += (_, ev) => _ = OnDownloadFileAsync(ev.FullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Warn($"No se pudo vigilar Descargas: {ex.Message}");
        }
    }

    /// <summary>Espera a que el navegador termine de escribir antes de avisar.</summary>
    private async Task OnDownloadFileAsync(string path)
    {
        if (!MediaFormats.TryGetKind(path, out _))
        {
            return;
        }

        var previous = -1L;
        for (var i = 0; i < 900; i++)
        {
            await Task.Delay(1000).ConfigureAwait(false);
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }

                // Sin permitir escritura: falla mientras otro programa siga escribiendo.
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length == previous && stream.Length > 0)
                {
                    break;
                }

                previous = stream.Length;
            }
            catch (IOException)
            {
                previous = -1;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
        }

        if (!DownloadFilter.IsCandidate(path, previous))
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_library.Items.Any(i => SamePath(i.Path, path)))
            {
                return;
            }

            _detectedDownloadPath = path;
            DownloadBannerText.Text = $"Nuevo fondo en Descargas: {Path.GetFileName(path)}";
            DownloadBanner.Visibility = Visibility.Visible;
        });
    }

    private async void OnImportDetectedDownloadClick(object sender, RoutedEventArgs e)
    {
        var path = _detectedDownloadPath;
        _detectedDownloadPath = null;
        DownloadBanner.Visibility = Visibility.Collapsed;
        if (path is null || !File.Exists(path))
        {
            return;
        }

        _showingDiscover = false;
        _showingSettings = false;
        UpdateNavVisuals();
        await AddFilesAsync([path]);
    }

    private void OnDismissDetectedDownloadClick(object sender, RoutedEventArgs e)
    {
        _detectedDownloadPath = null;
        DownloadBanner.Visibility = Visibility.Collapsed;
    }

    private void OnOptionToggled(object sender, RoutedEventArgs e)
    {
        if (_loadingOptions)
        {
            return;
        }

        // Solo se guarda el control que cambió: así el sonido no borra los ajustes de cada pantalla.
        _state = _stateStore.Load();
        var monitor = SelectedSingleMonitor;
        if (ReferenceEquals(sender, SoundSwitch))
        {
            _state.Muted = !SoundSwitch.IsOn;
            VolumeSlider.IsEnabled = SoundSwitch.IsOn;
        }
        else if (ReferenceEquals(sender, PauseBox) && PauseBox.SelectedItem is Choice<PauseMode> pause)
        {
            if (monitor is not null)
            {
                _state.SetMonitorPause(monitor.Id, pause.Value == _state.Pause ? null : pause.Value);
            }
            else
            {
                _state.Pause = pause.Value;
                foreach (var m in _monitors)
                {
                    _state.SetMonitorPause(m.Id, null);
                }
            }
        }
        else if (ReferenceEquals(sender, FitBox) && FitBox.SelectedItem is Choice<FitMode> fit)
        {
            if (monitor is not null)
            {
                _state.SetMonitorFit(monitor.Id, fit.Value == _state.Fit ? null : fit.Value);
            }
            else
            {
                _state.Fit = fit.Value;
                foreach (var m in _monitors)
                {
                    _state.SetMonitorFit(m.Id, null);
                }
            }
        }
        else
        {
            return;
        }

        SaveStateAndNotifyEngine();
    }

    private void OnSlideshowChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingOptions)
        {
            return;
        }

        _state = _stateStore.Load();
        _state.SlideshowMinutes = (SlideshowIntervalBox.SelectedItem as Choice<int>)?.Value ?? 0;
        _state.SlideshowSource = (SlideshowSourceBox.SelectedItem as Choice<string>)?.Value ?? Slideshow.All;
        _state.SlideshowShuffle = SlideshowShuffleSwitch.IsOn;
        _state.TransitionMs = (TransitionBox.SelectedItem as Choice<int>)?.Value ?? _state.TransitionMs;
        SaveStateAndNotifyEngine();
    }

    private void OnVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        var vol = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        VolumeValueText.Text = $"{vol} %";
        if (_loadingOptions)
        {
            return;
        }

        _pendingVolume = vol;
        _volumeDebounceTimer.Stop();
        _volumeDebounceTimer.Start();
    }

    private void FlushPendingVolume()
    {
        _volumeDebounceTimer.Stop();
        _state = _stateStore.Load();
        _state.Volume = _pendingVolume;
        SaveStateAndNotifyEngine();
    }

    private void OnOptionSelected(object sender, SelectionChangedEventArgs e) => OnOptionToggled(sender, e);

    private void OnSlideshowSelected(object sender, SelectionChangedEventArgs e) => OnSlideshowChanged(sender, e);

    private void SaveStateAndNotifyEngine()
    {
        _stateStore.Save(_state);
        _stateStamp = StateFileStamp();
        _ = IpcClient.SendAsync(new IpcRequest(IpcCommands.Reload));
    }

    private static DateTime StateFileStamp() => File.GetLastWriteTimeUtc(AppPaths.StateFile);

    // ---- start with Windows ---------------------------------------------------------------

    private static bool ReadAutostart()
    {
        try
        {
            // Una instancia de prueba (AETHERWALL_HOME) nunca toca la entrada de inicio real.
            if (AppPaths.InstanceSuffix.Length == 0 && Environment.ProcessPath is { } exe && Autostart.Default.RepairPath(exe))
            {
                Log.Info("Autostart entry pointed to an old location; updated");
            }

            return Autostart.Default.IsEnabled();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Error("Cannot read the autostart setting", ex);
            return false;
        }
    }

    private void OnAutostartToggled(object sender, RoutedEventArgs e)
    {
        if (_loadingOptions || Environment.ProcessPath is not { } exe)
        {
            return;
        }

        try
        {
            if (AutostartSwitch.IsOn)
            {
                Autostart.Default.Enable(exe);
            }
            else
            {
                Autostart.Default.Disable();
            }

            Log.Info($"Start with Windows: {(AutostartSwitch.IsOn ? "on" : "off")}");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Error("Cannot change the autostart setting", ex);
            ShowNotice("No se pudo cambiar el inicio con Windows.");
            _loadingOptions = true;
            AutostartSwitch.IsOn = !AutostartSwitch.IsOn;
            _loadingOptions = false;
        }
    }

    private static void EnsureEngine()
    {
        if (EngineHost.IsRunning() || Environment.ProcessPath is not { } exe)
        {
            return;
        }

        try
        {
            var nativeEngine = Path.Combine(AppContext.BaseDirectory, EngineHost.NativeExeName);
            var startInfo = File.Exists(nativeEngine)
                ? new ProcessStartInfo(nativeEngine) { UseShellExecute = false }
                : new ProcessStartInfo(exe, EngineHost.CommandLineSwitch) { UseShellExecute = false };
            Process.Start(startInfo)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("Cannot start the engine", ex);
        }
    }

    // ---- item menu ------------------------------------------------------------------------

    private void OnItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WallpaperItem item } element)
        {
            _menuItem = item;
            MenuFavoriteItem.Text = item.FavoriteTip;
            PopulateCollectionsMenu(item);
            ItemMenu.ShowAt(element, new FlyoutShowOptions { Position = e.GetPosition(element) });
            e.Handled = true;
        }
    }

    private void PopulateCollectionsMenu(WallpaperItem item)
    {
        MenuCollectionsItem.Items.Clear();
        foreach (var collection in _library.Collections)
        {
            var toggle = new ToggleMenuFlyoutItem
            {
                Text = collection.Name,
                IsChecked = _library.IsInCollection(collection.Id, item.Id),
            };
            var colId = collection.Id;
            toggle.Click += (_, _) =>
            {
                if (toggle.IsChecked)
                {
                    _library.AddToCollection(colId, item.Id);
                }
                else
                {
                    _library.RemoveFromCollection(colId, item.Id);
                }

                RefreshView();
            };
            MenuCollectionsItem.Items.Add(toggle);
        }

        if (_library.Collections.Count > 0)
        {
            MenuCollectionsItem.Items.Add(new MenuFlyoutSeparator());
        }

        var create = new MenuFlyoutItem { Text = "Nueva colección..." };
        create.Click += async (_, _) =>
        {
            var created = await PromptNewCollectionAsync();
            if (created is not null)
            {
                _library.AddToCollection(created.Id, item.Id);
                RefreshCollectionFilter(SelectedCollectionId);
                RefreshView();
            }
        };
        MenuCollectionsItem.Items.Add(create);
    }

    private async void OnMenuApplyClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is { } item)
        {
            await ApplyAsync(item);
        }
    }

    private void OnMenuRevealClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is { } item && File.Exists(item.Path))
        {
            OpenExplorer($"/select,\"{item.Path}\"");
        }
    }

    private void OnMenuRemoveClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is not { } item)
        {
            return;
        }

        _library.Remove(item.Id);
        _all.Remove(item);

        _state = _stateStore.Load();
        var devices = _state.Assignments.Where(a => SamePath(a.Value, item.Path)).Select(a => a.Key).ToList();
        if (devices.Count > 0)
        {
            devices.ForEach(d => _state.Assignments.Remove(d));
            SaveStateAndNotifyEngine();
        }

        RefreshView();
    }

    private void OnMenuFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is { } item)
        {
            ToggleFavorite(item);
        }
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WallpaperItem item })
        {
            ToggleFavorite(item);
        }
    }

    private void ToggleFavorite(WallpaperItem item)
    {
        if (_library.SetFavorite(item.Id, !item.IsFavorite) is { } updated)
        {
            item.IsFavorite = updated.Favorite;
            RefreshView();
        }
    }

    // ---- hover-expandable sidebar & navigation --------------------------------------------

    private void OnSidebarPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _pointerOverSidebar = true;
        AnimateSidebar(expanded: true);
    }

    private void OnSidebarPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerOverSidebar = false;
        AnimateSidebar(expanded: false);
    }

    private void AnimateSidebar(bool expanded)
    {
        TextBlock[] labels =
        [
            RailBrandLabel,
            RailLabelAll,
            RailLabelFavorites,
            RailLabelImages,
            RailLabelVideos,
            RailLabelWeb,
            RailLabelShaders,
            RailLabelDiscover,
            RailLabelSettings,
            RailStatusLabel,
        ];

        // Freeze whatever the previous animation reached so a quick in/out of the cursor continues from the
        // current position instead of snapping back to the resting size first.
        var currentWidth = SidebarRail.ActualWidth;
        var currentOpacity = RailBrandLabel.Opacity;
        _sidebarStoryboard?.Stop();
        SidebarRail.Width = currentWidth;
        foreach (var label in labels)
        {
            label.Opacity = currentOpacity;
        }

        var targetWidth = expanded ? 212.0 : 64.0;
        var targetOpacity = expanded ? 1.0 : 0.0;
        var sb = new Storyboard();

        // Opening: quick and decisive. Closing: a short grace period (so brushing past the edge does not
        // collapse it), labels fade first, then the rail glides back in with a soft ease-in-out.
        var widthAnim = new DoubleAnimation
        {
            To = targetWidth,
            Duration = TimeSpan.FromMilliseconds(expanded ? 240 : 320),
            BeginTime = expanded ? TimeSpan.Zero : TimeSpan.FromMilliseconds(180),
            EasingFunction = expanded
                ? new CubicEase { EasingMode = EasingMode.EaseOut }
                : new CubicEase { EasingMode = EasingMode.EaseInOut },
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(widthAnim, SidebarRail);
        Storyboard.SetTargetProperty(widthAnim, "Width");
        sb.Children.Add(widthAnim);

        foreach (var label in labels)
        {
            var fade = new DoubleAnimation
            {
                To = targetOpacity,
                Duration = TimeSpan.FromMilliseconds(expanded ? 200 : 140),
                BeginTime = expanded ? TimeSpan.FromMilliseconds(70) : TimeSpan.FromMilliseconds(120),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(fade, label);
            Storyboard.SetTargetProperty(fade, "Opacity");
            sb.Children.Add(fade);
        }

        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_sidebarStoryboard, sb))
            {
                return;
            }

            sb.Stop();
            SidebarRail.Width = targetWidth;
            foreach (var label in labels)
            {
                label.Opacity = targetOpacity;
            }
        };

        _sidebarStoryboard = sb;
        sb.Begin();
    }

    private void OnNavFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
        {
            StopHoverPreview();
            _activeFilter = tag;
            _showingSettings = false;
            _showingDiscover = false;
            UpdateNavVisuals();
            RefreshView();
        }
    }

    private async void OnNavDiscoverClick(object sender, RoutedEventArgs e)
    {
        StopHoverPreview();
        _showingDiscover = true;
        _showingSettings = false;
        UpdateNavVisuals();

        // La primera vez carga los populares; tras guardar la clave de Pixabay repite lo que hubiera elegido.
        if (!_discoverLoadedOnce)
        {
            _discoverLoadedOnce = true;
            await RunDiscoverSearchAsync(CurrentDiscoverTerm);
        }
    }

    private void OnNavSettingsClick(object sender, RoutedEventArgs e)
    {
        StopHoverPreview();
        _showingSettings = !_showingSettings;
        if (_showingSettings)
        {
            _showingDiscover = false;
        }

        UpdateNavVisuals();
    }

    private void OnSettingsBackClick(object sender, RoutedEventArgs e)
    {
        _showingSettings = false;
        UpdateNavVisuals();
    }

    private async void OnQuickPauseClick(object sender, RoutedEventArgs e)
    {
        _manualPaused = !_manualPaused;
        UpdateQuickPauseVisual();
        EnsureEngine();
        await IpcClient.SendAsync(new IpcRequest(IpcCommands.SetPaused, Paused: _manualPaused));
    }

    private void UpdateQuickPauseVisual()
    {
        QuickPauseIcon.Glyph = _manualPaused ? "\uE768" : "\uE769";
        QuickPauseText.Text = _manualPaused ? "Reanudar" : "Pausar";
    }

    private void UpdateNavVisuals()
    {
        LibraryView.Visibility = !_showingSettings && !_showingDiscover ? Visibility.Visible : Visibility.Collapsed;
        DiscoverView.Visibility = _showingDiscover && !_showingSettings ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = _showingSettings ? Visibility.Visible : Visibility.Collapsed;

        var activeBg = (Brush)Application.Current.Resources["StudioElevatedBrush"];
        var activeFg = (Brush)Application.Current.Resources["StudioInkBrush"];
        var mutedFg = (Brush)Application.Current.Resources["StudioMutedBrush"];
        var transparent = new SolidColorBrush(Colors.Transparent);

        Button[] filterButtons = [NavAllButton, NavFavoritesButton, NavImagesButton, NavVideosButton, NavWebButton, NavShadersButton];
        foreach (var btn in filterButtons)
        {
            var selected = !_showingSettings && !_showingDiscover && string.Equals(btn.Tag as string, _activeFilter, StringComparison.Ordinal);
            btn.Background = selected ? activeBg : transparent;
            btn.Foreground = selected ? activeFg : mutedFg;
        }

        NavDiscoverButton.Background = _showingDiscover && !_showingSettings ? activeBg : transparent;
        NavDiscoverButton.Foreground = _showingDiscover && !_showingSettings ? activeFg : mutedFg;
        NavSettingsButton.Background = _showingSettings ? activeBg : transparent;
        NavSettingsButton.Foreground = _showingSettings ? activeFg : mutedFg;

        // Con teclado la barra se abre al recibir el foco; al elegir sección se recoge para no tapar el contenido.
        if (SidebarRail.ActualWidth > 64 && Root.XamlRoot is { } root
            && FocusManager.GetFocusedElement(root) is Control { FocusState: FocusState.Keyboard })
        {
            AnimateSidebar(expanded: false);
        }

        ViewTitleText.Text = _activeFilter switch
        {
            "favorites" => "Favoritos",
            "images" => "Imágenes",
            "videos" => "Vídeos",
            "web" => "Web",
            "shaders" => "Shaders",
            _ => "Biblioteca",
        };
    }

    // ---- brillo al pasar el ratón y vista previa ampliada ----------------------------------

    private void OnLocalCardPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Grid grid)
        {
            return;
        }

        AnimateCardGlow(grid, visible: true);
        if (grid.DataContext is not WallpaperItem card)
        {
            return;
        }

        var exists = File.Exists(card.Path);
        var isAnimImg = exists && card.Kind == WallpaperKind.Image && MediaFormats.MayBeAnimated(card.Path);
        var animatedSource = exists && (card.Kind == WallpaperKind.Video || isAnimImg)
            ? card.Path
            : null;
        var highResImg = exists && card.Kind == WallpaperKind.Image
            ? new Uri(card.Path).AbsoluteUri
            : null;

        ScheduleHoverPreview(new HoverPreviewRequest(
            card.Name,
            card.MetadataText,
            card.Kind,
            card.Thumbnail,
            highResImg,
            animatedSource,
            isAnimImg));
    }

    private void OnRemoteCardPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Grid grid)
        {
            return;
        }

        AnimateCardGlow(grid, visible: true);
        if (grid.DataContext is not RemoteWallpaperItem card)
        {
            return;
        }

        var remote = card.Remote;
        var hasUrl = !string.IsNullOrEmpty(remote.DownloadUrl);
        var isAnimImg = hasUrl && remote.Kind == WallpaperKind.Image && (remote.IsAnimated || IsAnimatedUrl(remote.DownloadUrl));
        var animatedSource = hasUrl && (remote.Kind == WallpaperKind.Video || isAnimImg)
            ? remote.DownloadUrl
            : null;
        var highResImg = isAnimImg ? remote.DownloadUrl : remote.ThumbnailUrl;

        ScheduleHoverPreview(new HoverPreviewRequest(
            card.Title,
            card.MetaLine,
            remote.Kind,
            card.Thumbnail,
            highResImg,
            animatedSource,
            isAnimImg));
    }

    private static bool IsAnimatedUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return MediaFormats.MayBeAnimated(uri.AbsolutePath);
    }

    private void OnCardPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Grid grid)
        {
            AnimateCardGlow(grid, visible: false);
        }

        StopHoverPreview();
    }

    private void ScheduleHoverPreview(HoverPreviewRequest request)
    {
        StopHoverPreview();
        _pendingPreview = request;
        _hoverPreviewTimer.Start();
    }

    private void StartActiveHoverPreview()
    {
        _hoverPreviewTimer.Stop();
        if (_pendingPreview is not { } req)
        {
            return;
        }

        _activePreview = req;
        HoverPreviewTitle.Text = req.Title;
        HoverPreviewSubtitle.Text = req.AnimatedSource is not null
            ? $"{req.Subtitle} · Vista previa en bucle"
            : req.Subtitle;

        HoverPreviewBadgeText.Text = req.Kind switch
        {
            WallpaperKind.Video => "Vídeo",
            WallpaperKind.Web => "Web",
            WallpaperKind.Shader => "Shader",
            _ => req.IsAnimatedImage ? "Animado" : "Imagen",
        };
        HoverPreviewBadgeGlyph.Glyph = req.Kind switch
        {
            WallpaperKind.Video => "\uE714",
            WallpaperKind.Web => "\uE774",
            WallpaperKind.Shader => "\uE790",
            _ => req.IsAnimatedImage ? "\uE768" : "\uEB9F",
        };

        HoverPreviewImage.Source = req.Poster;
        HoverPreviewFrame.Opacity = 0;

        if (!string.IsNullOrEmpty(req.HighResImageUri))
        {
            try
            {
                HoverPreviewImage.Source = new BitmapImage(new Uri(req.HighResImageUri));
            }
            catch (UriFormatException)
            {
            }
        }

        if (req.AnimatedSource is not null)
        {
            if (MpvPreviewSession.IsAvailable)
            {
                HoverPreviewStatusPill.Visibility = Visibility.Visible;
                HoverPreviewSpinner.IsActive = true;
                HoverPreviewStatusText.Text = "Cargando vista previa…";

                EnsureHoverPreviewBitmap();
                MpvPreviewSession? session = null;
                session = new MpvPreviewSession(
                    req.AnimatedSource,
                    HoverPreviewWidth,
                    HoverPreviewHeight,
                    onFrameReady: () => DispatcherQueue.TryEnqueue(() =>
                    {
                        if (session is not null)
                        {
                            OnHoverPreviewFrameReady(session);
                        }
                    }),
                    onFailed: reason => DispatcherQueue.TryEnqueue(() =>
                    {
                        if (session is not null)
                        {
                            OnHoverPreviewFailed(session, req, reason);
                        }
                    }));
                _hoverPreviewSession = session;
            }
            else if (req.IsAnimatedImage)
            {
                // Si libmpv no está disponible, dejamos BitmapImage (anima GIF).
                HoverPreviewSpinner.IsActive = false;
                HoverPreviewStatusPill.Visibility = Visibility.Collapsed;
            }
            else
            {
                HoverPreviewSpinner.IsActive = false;
                HoverPreviewStatusText.Text = "Vista estática (libmpv no disponible)";
                HoverPreviewStatusPill.Visibility = Visibility.Visible;
            }
        }
        else
        {
            HoverPreviewSpinner.IsActive = false;
            HoverPreviewStatusPill.Visibility = Visibility.Collapsed;
        }

        AnimateHoverPreviewPanel(visible: true);
    }

    private void EnsureHoverPreviewBitmap()
    {
        if (_hoverPreviewBitmap is not null && _hoverPreviewBytes is not null)
        {
            return;
        }

        _hoverPreviewBitmap = new WriteableBitmap(HoverPreviewWidth, HoverPreviewHeight);
        _hoverPreviewBytes = new byte[HoverPreviewWidth * HoverPreviewHeight * 4];
        HoverPreviewFrame.Source = _hoverPreviewBitmap;
    }

    private void OnHoverPreviewFrameReady(MpvPreviewSession session)
    {
        if (!ReferenceEquals(_hoverPreviewSession, session)
            || _hoverPreviewBitmap is null
            || _hoverPreviewBytes is null)
        {
            return;
        }

        if (!session.CopyLatestFrame(_hoverPreviewBytes))
        {
            return;
        }

        using (var stream = _hoverPreviewBitmap.PixelBuffer.AsStream())
        {
            stream.Position = 0;
            stream.Write(_hoverPreviewBytes, 0, _hoverPreviewBytes.Length);
        }

        _hoverPreviewBitmap.Invalidate();

        if (HoverPreviewFrame.Opacity < 1)
        {
            HoverPreviewSpinner.IsActive = false;
            HoverPreviewStatusPill.Visibility = Visibility.Collapsed;
            HoverPreviewFrame.Opacity = 1;
        }
    }

    private void OnHoverPreviewFailed(MpvPreviewSession session, HoverPreviewRequest req, string reason)
    {
        if (!ReferenceEquals(_hoverPreviewSession, session))
        {
            return;
        }

        Log.Warn($"Vista previa fallida: {reason}");
        HoverPreviewFrame.Opacity = 0;

        if (req.IsAnimatedImage && !string.IsNullOrEmpty(req.HighResImageUri))
        {
            HoverPreviewSpinner.IsActive = false;
            HoverPreviewStatusPill.Visibility = Visibility.Collapsed;
            return;
        }

        HoverPreviewSpinner.IsActive = false;
        HoverPreviewStatusText.Text = "Vista estática (no se pudo reproducir)";
        HoverPreviewStatusPill.Visibility = Visibility.Visible;
    }

    private void StopHoverPreview()
    {
        _hoverPreviewTimer.Stop();
        _pendingPreview = null;
        _activePreview = null;

        HoverPreviewSpinner.IsActive = false;
        HoverPreviewStatusPill.Visibility = Visibility.Collapsed;
        HoverPreviewFrame.Opacity = 0;

        var session = _hoverPreviewSession;
        _hoverPreviewSession = null;
        session?.Dispose();

        if (HoverPreviewOverlay.Visibility == Visibility.Visible)
        {
            AnimateHoverPreviewPanel(visible: false);
        }
    }

    private void AnimateHoverPreviewPanel(bool visible)
    {
        _hoverPreviewStoryboard?.Stop();

        if (visible)
        {
            HoverPreviewOverlay.Visibility = Visibility.Visible;
        }

        var ease = new CubicEase { EasingMode = visible ? EasingMode.EaseOut : EasingMode.EaseIn };
        var duration = TimeSpan.FromMilliseconds(visible ? 180 : 120);
        var sb = new Storyboard();

        var fade = new DoubleAnimation { To = visible ? 1.0 : 0.0, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(fade, HoverPreviewOverlay);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);

        var scaleX = new DoubleAnimation { To = visible ? 1.0 : 0.94, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(scaleX, HoverPreviewTransform);
        Storyboard.SetTargetProperty(scaleX, "ScaleX");
        sb.Children.Add(scaleX);

        var scaleY = new DoubleAnimation { To = visible ? 1.0 : 0.94, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(scaleY, HoverPreviewTransform);
        Storyboard.SetTargetProperty(scaleY, "ScaleY");
        sb.Children.Add(scaleY);

        var shiftY = new DoubleAnimation { To = visible ? 0.0 : 10.0, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(shiftY, HoverPreviewTransform);
        Storyboard.SetTargetProperty(shiftY, "TranslateY");
        sb.Children.Add(shiftY);

        if (!visible)
        {
            sb.Completed += (_, _) =>
            {
                if (_activePreview is null)
                {
                    HoverPreviewOverlay.Visibility = Visibility.Collapsed;
                }
            };
        }

        _hoverPreviewStoryboard = sb;
        sb.Begin();
    }

    private static void AnimateCardGlow(Grid cardGrid, bool visible)
    {
        var glow = FindChildByTag<Border>(cardGrid, "HoverGlow");
        if (glow is null)
        {
            return;
        }

        var sb = new Storyboard();
        var anim = new DoubleAnimation
        {
            To = visible ? 1.0 : 0.0,
            Duration = TimeSpan.FromMilliseconds(visible ? 140 : 180),
            EasingFunction = new CubicEase { EasingMode = visible ? EasingMode.EaseOut : EasingMode.EaseIn },
        };
        Storyboard.SetTarget(anim, glow);
        Storyboard.SetTargetProperty(anim, "Opacity");
        sb.Children.Add(anim);
        sb.Begin();
    }

    private static T? FindChildByTag<T>(Panel panel, string tag) where T : FrameworkElement
    {
        foreach (var child in panel.Children)
        {
            if (child is T typed && string.Equals(typed.Tag as string, tag, StringComparison.Ordinal))
            {
                return typed;
            }
        }

        return null;
    }

    // ---- online discover / workshop (M6+) -------------------------------------------------

    private async void OnDiscoverSearchClick(object sender, RoutedEventArgs e) => await SearchTypedTextAsync();

    private async Task SearchTypedTextAsync()
    {
        _activeDiscoverCategory = string.IsNullOrWhiteSpace(DiscoverSearchBox.Text) ? "popular" : string.Empty;
        UpdateDiscoverChipVisuals();
        await RunDiscoverSearchAsync(CurrentDiscoverTerm);
    }

    private async void OnDiscoverSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            await SearchTypedTextAsync();
        }
    }

    private async void OnDiscoverFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingDiscoverFilters || !_discoverLoadedOnce)
        {
            return;
        }

        await RunDiscoverSearchAsync(CurrentDiscoverTerm);
    }

    private async void OnDiscoverChipClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string cat })
        {
            return;
        }

        _activeDiscoverCategory = cat;
        UpdateDiscoverChipVisuals();

        _syncingDiscoverFilters = true;
        DiscoverFilterBox.SelectedIndex = cat == "animated" ? 2 : 0; // Animados o Todo
        DiscoverSearchBox.Text = string.Empty; // el chip ya indica la categoría
        _syncingDiscoverFilters = false;

        await RunDiscoverSearchAsync(CurrentDiscoverTerm);
    }

    private Button[] DiscoverCategories =>
        [CatPopular, CatAnimated, CatCars, CatAnime, CatGames, CatCyberpunk, CatNature, CatSpace, CatFantasy, CatRetro, CatMinimal];

    private void UpdateDiscoverChipVisuals()
    {
        var activeBg = (Brush)Application.Current.Resources["StudioAccentBrush"];
        var activeFg = (Brush)Application.Current.Resources["StudioAccentTextBrush"];
        var idleBg = (Brush)Application.Current.Resources["StudioCardBrush"];
        var idleFg = (Brush)Application.Current.Resources["StudioBodyBrush"];
        var idleBorder = (Brush)Application.Current.Resources["StudioBorderBrush"];

        foreach (var chip in DiscoverCategories)
        {
            var isSelected = string.Equals(chip.Tag as string, _activeDiscoverCategory, StringComparison.OrdinalIgnoreCase);
            chip.Background = isSelected ? activeBg : idleBg;
            chip.Foreground = isSelected ? activeFg : idleFg;
            chip.BorderBrush = isSelected ? activeBg : idleBorder;
        }

        UpdateExternalSitesTitle();
    }

    /// <param name="term">Lo que se busca, o null para pedir la página siguiente de la última búsqueda.</param>
    private async Task RunDiscoverSearchAsync(string? term)
    {
        var loadMore = term is null;
        if (term is not null)
        {
            _discoverTerm = term;
            _discoverPage = 1;
        }

        var page = loadMore ? _discoverPage + 1 : 1;

        _discoverCts?.Cancel();
        _discoverCts?.Dispose();
        var cts = new CancellationTokenSource();
        _discoverCts = cts;

        DiscoverSearchButton.IsEnabled = false;
        DiscoverNoResults.Visibility = Visibility.Collapsed;
        DiscoverWarningText.Visibility = Visibility.Collapsed;
        if (loadMore)
        {
            // El anillo queda arriba, fuera de la vista: el propio botón avisa de que está cargando.
            DiscoverMoreResultsButton.IsEnabled = false;
            DiscoverMoreResultsButton.Content = "Cargando…";
        }
        else
        {
            DiscoverMoreResultsButton.Visibility = Visibility.Collapsed;
            DiscoverLoadingRing.IsActive = true;
            DiscoverLoadingRing.Visibility = Visibility.Visible;
            _discoverSections.Clear();
            DiscoverCountText.Text = string.Empty;
        }

        var providerId = (DiscoverProviderBox.SelectedItem as Choice<string?>)?.Value;
        var filter = (DiscoverFilterBox.SelectedItem as Choice<ContentMediaFilter>)?.Value ?? ContentMediaFilter.All;
        var query = new ContentSearchQuery(_discoverTerm, filter, Page: page, PageSize: 24);

        try
        {
            var (items, warnings) = await _aggregator.SearchAsync(query, providerId, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            var added = 0;
            foreach (var remote in items)
            {
                if (_discoverSections.SelectMany(g => g).Any(c => c.Remote.ProviderId == remote.ProviderId && c.Remote.Id == remote.Id))
                {
                    continue;
                }

                var card = new RemoteWallpaperItem(remote)
                {
                    // Los incluidos ya están en el equipo: se aplican sin descargar.
                    LocalPath = remote.ProviderId == "included" ? remote.DownloadUrl : _downloader.FindDownloaded(remote),
                };
                if (!string.IsNullOrEmpty(remote.ThumbnailUrl))
                {
                    try
                    {
                        card.Thumbnail = new BitmapImage(new Uri(remote.ThumbnailUrl));
                    }
                    catch (UriFormatException)
                    {
                    }
                }
                else if (remote.Kind == WallpaperKind.Shader && card.LocalPath is { } shader)
                {
                    _ = LoadShaderThumbnailAsync(card, shader);
                }
                else if (remote.Kind == WallpaperKind.Video && !string.IsNullOrEmpty(remote.DownloadUrl))
                {
                    _ = LoadRemoteVideoThumbnailAsync(card, remote.DownloadUrl);
                }

                SectionFor(remote).Add(card);
                added++;
            }

            // Si no llegó nada por un fallo de red, la página no cuenta y se puede volver a pedir.
            var retryPage = loadMore && added == 0 && warnings.Count > 0;
            if (!retryPage)
            {
                _discoverPage = page;
            }

            var count = _discoverSections.Sum(g => g.Count);
            DiscoverCountText.Text = count == 1 ? "1 fondo" : $"{count} fondos";
            DiscoverNoResults.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            DiscoverMoreResultsButton.Visibility = (added > 0 || retryPage) && providerId is not ("workshop" or "included")
                && (filter != ContentMediaFilter.Animated || !string.IsNullOrEmpty(_state.PixabayApiKey))
                ? Visibility.Visible
                : Visibility.Collapsed;

            if (providerId == "pixabay" && string.IsNullOrEmpty(_state.PixabayApiKey))
            {
                warnings = ["Para buscar en Pixabay añade tu clave gratuita en Configuración → Fuentes en línea."];
            }

            if (warnings.Count > 0)
            {
                DiscoverWarningText.Text = string.Join(" · ", warnings);
                DiscoverWarningText.Visibility = Visibility.Visible;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or OperationCanceledException)
        {
            Log.Warn($"La búsqueda falló: {ex.Message}");
            DiscoverWarningText.Text = "No se pudo completar la búsqueda. Revisa tu conexión e inténtalo de nuevo.";
            DiscoverWarningText.Visibility = Visibility.Visible;
        }
        finally
        {
            if (ReferenceEquals(_discoverCts, cts))
            {
                DiscoverLoadingRing.IsActive = false;
                DiscoverLoadingRing.Visibility = Visibility.Collapsed;
                DiscoverSearchButton.IsEnabled = true;
                DiscoverMoreResultsButton.IsEnabled = true;
                DiscoverMoreResultsButton.Content = "Cargar más";
            }
        }
    }

    private async void OnDiscoverLoadMoreClick(object sender, RoutedEventArgs e) => await RunDiscoverSearchAsync(term: null);

    /// <summary>Los bloques aparecen solo cuando tienen fondos y siempre en el mismo orden.</summary>
    private DiscoverSection SectionFor(RemoteWallpaper remote)
    {
        var (order, title, hint) = remote.Kind switch
        {
            WallpaperKind.Shader => (1, "Interactivos", "Siguen al ratón y no hay que descargarlos"),
            _ when remote.IsAnimated || remote.Kind != WallpaperKind.Image => (0, "Animados", "Vídeos en bucle para descargar"),
            _ => (2, "Imágenes", "Fondos fijos en alta resolución"),
        };
        var section = _discoverSections.FirstOrDefault(g => g.Order == order);
        if (section is null)
        {
            section = new DiscoverSection(order, title, hint);
            _discoverSections.Insert(_discoverSections.Count(g => g.Order < order), section);
        }

        return section;
    }

    private static async Task LoadShaderThumbnailAsync(RemoteWallpaperItem card, string path)
    {
        var png = await Task.Run(() => ShaderThumbnailer.GetOrCreate(path));
        if (png is not null)
        {
            card.Thumbnail = new BitmapImage(new Uri(png));
        }
    }

    private static async Task LoadRemoteVideoThumbnailAsync(RemoteWallpaperItem card, string videoUrl)
    {
        try
        {
            var cachedPng = await VideoThumbnailer.GetOrCreateAsync(videoUrl);
            if (!string.IsNullOrEmpty(cachedPng) && File.Exists(cachedPng))
            {
                card.Thumbnail = new BitmapImage(new Uri(cachedPng));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
        }
    }

    private async void OnRemoteActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: RemoteWallpaperItem card })
        {
            return;
        }

        if (card.IsDownloaded && !File.Exists(card.LocalPath))
        {
            if (card.Remote.ProviderId == "included")
            {
                ShowNotice("Falta un archivo de AetherWall. Vuelve a instalar la app para recuperarlo.");
                return;
            }

            card.LocalPath = null; // el archivo se borró: se descarga otra vez
        }

        // Already downloaded -> apply straight to the selected monitor(s).
        if (card.IsDownloaded && card.LocalPath is { } localPath)
        {
            var existing = _all.FirstOrDefault(i => SamePath(i.Path, localPath));
            if (existing is null && File.Exists(localPath))
            {
                // Se quitó de la biblioteca: se vuelve a añadir en vez de no hacer nada.
                await AddFilesAsync([localPath]);
                existing = _all.FirstOrDefault(i => SamePath(i.Path, localPath));
            }

            if (existing is not null)
            {
                await ApplyAsync(existing);
            }

            return;
        }

        // Downloading -> cancel cleanly (keeps .part file for resume).
        if (card.IsDownloading)
        {
            card.DownloadCts?.Cancel();
            return;
        }

        var cts = new CancellationTokenSource();
        card.DownloadCts = cts;
        card.DownloadPercent = 0;
        card.IsDownloading = true;

        var progress = new Progress<DownloadProgress>(p =>
        {
            if (p.Percent is { } pct)
            {
                card.DownloadPercent = pct;
            }
        });

        try
        {
            var provider = _aggregator.FindProvider(card.Remote.ProviderId);
            var result = await _downloader.DownloadAsync(card.Remote, provider, progress, ct: cts.Token);
            card.LocalPath = result.FilePath;

            var libItem = _library.Add(result.FilePath, out var isNew);
            if (libItem is not null && isNew)
            {
                AddCard(libItem);
                RefreshView();
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log.Error($"Download failed for '{card.Title}'", ex);
            ShowModal(
                title: "No se pudo descargar el fondo",
                message: $"No se pudo descargar «{card.Title}» desde {card.ProviderLabel}: {ex.Message}",
                iconGlyph: "\uEA39");
        }
        finally
        {
            card.IsDownloading = false;
            card.DownloadCts = null;
            cts.Dispose();
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => RefreshView();

    private bool Matches(WallpaperItem item)
    {
        var inFilter = _activeFilter switch
        {
            "favorites" => item.IsFavorite,
            "images" => item.Kind == WallpaperKind.Image,
            "videos" => item.Kind == WallpaperKind.Video,
            "web" => item.Kind == WallpaperKind.Web,
            "shaders" => item.Kind == WallpaperKind.Shader,
            _ => true,
        };
        if (!inFilter)
        {
            return false;
        }

        if (SelectedCollectionId is { } colId && !_library.IsInCollection(colId, item.Id))
        {
            return false;
        }

        var query = SearchBox.Text.Trim();
        return query.Length == 0 || item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.LogsDir);
        OpenExplorer($"\"{AppPaths.LogsDir}\"");
    }

    private void OpenExplorer(string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warn($"No se pudo abrir el Explorador: {ex.Message}");
            ShowNotice("No se pudo abrir el Explorador de archivos.");
        }
    }

    // ---- teclado y tamaño de ventana -----------------------------------------------------

    private void OnGalleryContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        // Shift+F10 o la tecla de menú: con ratón ya lo atiende RightTapped.
        if (args.TryGetPosition(sender, out _) || args.OriginalSource is not GridViewItem { Content: WallpaperItem item } container)
        {
            return;
        }

        _menuItem = item;
        MenuFavoriteItem.Text = item.FavoriteTip;
        PopulateCollectionsMenu(item);
        ItemMenu.ShowAt(container);
        args.Handled = true;
    }

    private void OnSidebarGotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is Control { FocusState: FocusState.Keyboard })
        {
            AnimateSidebar(expanded: true);
        }
    }

    private void OnSidebarLostFocus(object sender, RoutedEventArgs e)
    {
        // Al pulsar otra sección el foco salta de botón: no se cierra mientras el ratón siga encima.
        if (!_pointerOverSidebar && SidebarRail.ActualWidth > 64)
        {
            AnimateSidebar(expanded: false);
        }
    }

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // En ventanas estrechas los controles pasan a una segunda fila para no cortarse.
        var narrow = e.NewSize.Width < 980;
        foreach (var controls in new[] { LibraryControls, DiscoverControls })
        {
            Grid.SetRow(controls, narrow ? 1 : 0);
            Grid.SetColumn(controls, narrow ? 0 : 1);
            controls.Margin = new Thickness(0, narrow ? 10 : 0, 0, 0);
        }

        ExternalSitesHint.Visibility = e.NewSize.Height < 600 ? Visibility.Collapsed : Visibility.Visible;
        var narrowDiscover = e.NewSize.Width < 1300;
        Grid.SetRow(DiscoverDropdowns, narrowDiscover ? 1 : 0);
        Grid.SetColumn(DiscoverDropdowns, narrowDiscover ? 0 : 1);
        DiscoverDropdowns.Margin = new Thickness(0, narrowDiscover ? 8 : 0, 0, 0);
    }

    /// <summary>La rueda del ratón desplaza las filas horizontales que no caben.</summary>
    private void OnHorizontalRowWheel(object sender, PointerRoutedEventArgs e)
    {
        if (sender is ScrollViewer { ScrollableWidth: > 0 } row)
        {
            var delta = e.GetCurrentPoint(row).Properties.MouseWheelDelta;
            row.ChangeView(row.HorizontalOffset - delta, null, null);
            e.Handled = true;
        }
    }

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape && ModalOverlay.Visibility == Visibility.Visible)
        {
            CloseModal();
            e.Handled = true;
        }
    }

    // ---- updates (Velopack + GitHub Releases) ---------------------------------------------

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e) =>
        await CheckForUpdatesAsync(silent: false);

    private async Task CheckForUpdatesAsync(bool silent)
    {
        if (_checkingOrUpdating)
        {
            return;
        }

        _checkingOrUpdating = true;
        CheckUpdatesButton.IsEnabled = false;
        if (!silent)
        {
            UpdateStatusText.Text = "Comprobando...";
        }

        try
        {
            var result = await _updates.CheckForUpdatesAsync();
            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable:
                    _pendingUpdate = result;
                    UpdateStatusText.Text = result.Message;
                    SettingsUpdateDot.Visibility = Visibility.Visible;
                    SettingsInstallUpdateButton.Visibility = Visibility.Visible;

                    // Pop up the centered animated modal automatically when a new release is discovered
                    // (or whenever the user explicitly clicked "Buscar actualizaciones").
                    if (!silent || !string.Equals(_lastPromptedUpdateVersion, result.TargetVersion, StringComparison.OrdinalIgnoreCase))
                    {
                        _lastPromptedUpdateVersion = result.TargetVersion;
                        ShowModal(
                            title: $"Actualización disponible · {result.TargetVersion}",
                            message: $"Hay una nueva versión de AetherWall ({result.TargetVersion}) lista para instalar. Al actualizar se cerrará el motor un instante y la app se reiniciará sola.",
                            iconGlyph: "\uE896",
                            primaryText: "Actualizar ahora",
                            secondaryText: "Más tarde",
                            onPrimary: () => _ = StartUpdateDownloadAsync());
                    }
                    break;
                case UpdateCheckStatus.UpToDate:
                    _pendingUpdate = null;
                    UpdateStatusText.Text = result.Message;
                    SettingsUpdateDot.Visibility = Visibility.Collapsed;
                    SettingsInstallUpdateButton.Visibility = Visibility.Collapsed;
                    if (!silent)
                    {
                        ShowModal(
                            title: "AetherWall está actualizado",
                            message: $"Ya estás usando la última versión disponible ({UpdateService.CurrentVersion}).",
                            iconGlyph: "\uE73E");
                    }
                    break;
                case UpdateCheckStatus.Error:
                    if (!silent || UpdateStatusText.Text.Contains("Comprobando", StringComparison.Ordinal))
                    {
                        UpdateStatusText.Text = result.Message;
                    }
                    if (!silent)
                    {
                        ShowModal(
                            title: "No se pudo comprobar actualizaciones",
                            message: "Verifica tu conexión a internet e inténtalo de nuevo.",
                            iconGlyph: "\uE7BA");
                    }
                    break;
            }
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
            _checkingOrUpdating = false;
        }
    }

    private async void OnInstallUpdateClick(object sender, RoutedEventArgs e) => await StartUpdateDownloadAsync();

    private async Task StartUpdateDownloadAsync()
    {
        if (_checkingOrUpdating || _pendingUpdate is not { } available)
        {
            return;
        }

        _checkingOrUpdating = true;
        CheckUpdatesButton.IsEnabled = false;
        SettingsInstallUpdateButton.IsEnabled = false;
        UpdateProgressBar.Value = 0;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateStatusText.Text = "Descargando actualización...";

        ShowModal(
            title: $"Actualizando a {available.TargetVersion}",
            message: $"Descargando AetherWall {available.TargetVersion}...",
            iconGlyph: "\uE896",
            secondaryText: "Ocultar");
        _modalShowsUpdate = true;
        ModalProgressBar.Value = 0;
        ModalProgressBar.Visibility = Visibility.Visible;

        try
        {
            await _updates.DownloadAndApplyAsync(available, progress =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    UpdateProgressBar.Value = progress;
                    UpdateStatusText.Text = $"Descargando actualización... {progress}%";
                    if (_modalShowsUpdate)
                    {
                        // Si entretanto se abrió otro aviso, su texto no se toca.
                        ModalProgressBar.Value = progress;
                        ModalMessageText.Text = $"Descargando AetherWall {available.TargetVersion}... {progress}%";
                    }
                });
            });

            // Con instalador la app ya se habría cerrado: se abrió la página de descarga.
            FinishUpdateAttempt("Se abrió la página de descarga en tu navegador.");
            if (_modalShowsUpdate)
            {
                CloseModal();
            }
        }
#pragma warning disable CA1031 // Cualquier fallo al actualizar debe verse, no cerrar la app.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Error("Failed to download or apply update", ex);
            FinishUpdateAttempt("No se pudo descargar la actualización.");
            ShowModal(
                title: "Error al actualizar",
                message: "No se pudo descargar o aplicar la actualización. Revisa los registros e inténtalo de nuevo.",
                iconGlyph: "\uEA39");
        }
    }

    private void FinishUpdateAttempt(string status)
    {
        UpdateStatusText.Text = status;
        UpdateProgressBar.Visibility = Visibility.Collapsed;
        CheckUpdatesButton.IsEnabled = true;
        SettingsInstallUpdateButton.IsEnabled = true;
        _checkingOrUpdating = false;
    }

    // ---- centered animated modal overlay --------------------------------------------------

    private void ShowModal(
        string title,
        string message,
        string iconGlyph = "\uE946",
        string? primaryText = null,
        string secondaryText = "Cerrar",
        Action? onPrimary = null)
    {
        StopHoverPreview();
        ModalTitleText.Text = title;
        ModalMessageText.Text = message;
        ModalIconGlyph.Glyph = iconGlyph;
        ModalSecondaryButton.Content = secondaryText;
        ModalProgressBar.Visibility = Visibility.Collapsed;
        _modalShowsUpdate = false;

        _modalPrimaryAction = onPrimary;
        if (!string.IsNullOrEmpty(primaryText) && onPrimary is not null)
        {
            ModalPrimaryButton.Content = primaryText;
            ModalPrimaryButton.IsEnabled = true;
            ModalPrimaryButton.Visibility = Visibility.Visible;
        }
        else
        {
            ModalPrimaryButton.Visibility = Visibility.Collapsed;
        }

        _modalStoryboard?.Stop();
        ModalOverlay.Visibility = Visibility.Visible;

        var sb = new Storyboard();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        AddDoubleAnim(sb, ModalBackdrop, "Opacity", 0, 1, 180, ease);
        AddDoubleAnim(sb, ModalCard, "Opacity", 0, 1, 200, ease);
        AddDoubleAnim(sb, ModalTransform, "ScaleX", 0.93, 1.0, 220, ease);
        AddDoubleAnim(sb, ModalTransform, "ScaleY", 0.93, 1.0, 220, ease);
        AddDoubleAnim(sb, ModalTransform, "TranslateY", 14, 0, 220, ease);

        _modalStoryboard = sb;
        sb.Begin();

        DispatcherQueue.TryEnqueue(() =>
            (ModalPrimaryButton.Visibility == Visibility.Visible ? ModalPrimaryButton : ModalSecondaryButton).Focus(FocusState.Programmatic));
    }

    private void CloseModal()
    {
        if (ModalOverlay.Visibility != Visibility.Visible)
        {
            return;
        }

        _modalStoryboard?.Stop();
        var sb = new Storyboard();
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        AddDoubleAnim(sb, ModalBackdrop, "Opacity", null, 0, 150, ease);
        AddDoubleAnim(sb, ModalCard, "Opacity", null, 0, 150, ease);
        AddDoubleAnim(sb, ModalTransform, "ScaleX", null, 0.95, 150, ease);
        AddDoubleAnim(sb, ModalTransform, "ScaleY", null, 0.95, 150, ease);
        AddDoubleAnim(sb, ModalTransform, "TranslateY", null, 10, 150, ease);

        sb.Completed += (_, _) => ModalOverlay.Visibility = Visibility.Collapsed;
        _modalStoryboard = sb;
        sb.Begin();
    }

    private static void AddDoubleAnim(Storyboard sb, DependencyObject target, string property, double? from, double to, int ms, EasingFunctionBase ease)
    {
        var anim = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = ease,
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, property);
        sb.Children.Add(anim);
    }

    private void OnModalCloseClick(object sender, RoutedEventArgs e) => CloseModal();

    private void OnModalBackdropTapped(object sender, TappedRoutedEventArgs e) => CloseModal();

    private void OnModalPrimaryClick(object sender, RoutedEventArgs e) => _modalPrimaryAction?.Invoke();

    // ---- view state -----------------------------------------------------------------------

    private void RefreshView()
    {
        foreach (var item in _all)
        {
            item.IsActive = _state.Assignments.Values.Any(p => SamePath(p, item.Path));
        }

        var visible = _all.Where(Matches).ToList();
        SyncObservable(_items, visible);

        var (libraryEmpty, nothingFound) = (_all.Count == 0, _all.Count > 0 && visible.Count == 0);
        EmptyState.Visibility = libraryEmpty ? Visibility.Visible : Visibility.Collapsed;
        NoResults.Visibility = nothingFound ? Visibility.Visible : Visibility.Collapsed;
        Gallery.Visibility = libraryEmpty || nothingFound ? Visibility.Collapsed : Visibility.Visible;
        AddGhostCard.Visibility = !libraryEmpty && !nothingFound && string.IsNullOrWhiteSpace(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        var hasActive = _monitors.Any(m => _state.TryGetAssignment(m.Id, m.DeviceName, out _));
        QuickPauseButton.Visibility = hasActive ? Visibility.Visible : Visibility.Collapsed;
        QuickClearButton.Visibility = hasActive ? Visibility.Visible : Visibility.Collapsed;
        UpdateQuickPauseVisual();

        CountBadgeText.Text = visible.Count == 1
            ? "1 fondo"
            : $"{visible.Count} fondos";

        _ = RefreshStatusAsync();
    }

    private static void SyncObservable(ObservableCollection<WallpaperItem> target, List<WallpaperItem> desired)
    {
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(target[i]))
            {
                target.RemoveAt(i);
            }
        }

        for (var i = 0; i < desired.Count; i++)
        {
            if (i >= target.Count || !ReferenceEquals(target[i], desired[i]))
            {
                target.Insert(i, desired[i]);
            }
        }
    }

    private async Task RefreshStatusAsync()
    {
        if (_refreshingStatus)
        {
            return;
        }

        // Minimizada no hay nada que refrescar.
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
        {
            return;
        }

        _refreshingStatus = true;
        try
        {
            RefreshMonitors();

            var running = EngineHost.IsRunning();
            IpcResponse? ipc = running ? await IpcClient.SendAsync(new IpcRequest(IpcCommands.Status)) : null;

            RailStatusDot.Fill = running ? _runningBrush : _idleBrush;
            RailStatusLabel.Text = running ? "Activo" : "Inactivo";

            // La bandeja puede pausar y la rotación cambia el fondo: la ventana debe reflejarlo.
            if (ipc is not null && ipc.Paused != _manualPaused)
            {
                _manualPaused = ipc.Paused;
                UpdateQuickPauseVisual();
            }

            var stamp = StateFileStamp();
            if (stamp != _stateStamp)
            {
                _stateStamp = stamp;
                _state = _stateStore.Load();
                SyncOptionsFromState();
                RefreshView();
            }

            var sourceProblems = ipc?.Problems ?? _statusStore.Load().Problems;
            var problems = sourceProblems.Where(p => _state.Assignments.Values.Any(a => SamePath(a, p.File))).ToList();
            var message = string.Join(Environment.NewLine, problems.Select(p => _monitors.Count > 1 ? $"Pantalla {p.Monitor}: {p.Message}" : p.Message));
            if (message.Length == 0)
            {
                _lastEngineErrorMessage = null;
            }
            else if (!string.Equals(_lastEngineErrorMessage, message, StringComparison.Ordinal))
            {
                _lastEngineErrorMessage = message;
                ShowModal(
                    title: "No se pudo mostrar un fondo",
                    message: message,
                    iconGlyph: "\uEA39");
            }
        }
        finally
        {
            _refreshingStatus = false;
        }
    }

    private void ShowNotice(string message) =>
        ShowModal(title: "Aviso", message: message, iconGlyph: "\uE7BA");

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string file, int index, out nint large, out nint small, uint count);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, nint token, out nint path);
}
