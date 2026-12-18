using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AetherWall.Core;
using AetherWall.Engine;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;

namespace AetherWall.App;

public sealed partial class MainWindow : Window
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

    private static readonly Choice<PerformanceProfile>[] ProfileChoices =
    [
        new("Eco (suspensión profunda tras 1 min)", PerformanceProfile.Eco),
        new("Equilibrado (recomendado · tras 5 min)", PerformanceProfile.Balanced),
        new("Alto rendimiento (sin suspensión profunda)", PerformanceProfile.HighPerformance),
    ];

    private readonly List<WallpaperItem> _all = [];
    private readonly ObservableCollection<WallpaperItem> _videoItems = [];
    private readonly ObservableCollection<WallpaperItem> _imageItems = [];
    private readonly ObservableCollection<WallpaperItem> _webItems = [];
    private readonly JsonStore<EngineStatus> _statusStore = Stores.Status();
    private readonly Library _library = Library.OpenDefault();
    private readonly JsonStore<AppState> _stateStore = Stores.State();
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(45) };
    private readonly UpdateService _updates = new();
    private UpdateCheckResult? _pendingUpdate;
    private string _activeFilter = "all";
    private bool _showingSettings;
    private bool _manualPaused;
    private bool _checkingOrUpdating;
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private AppState _state;
    private WallpaperItem? _menuItem;
    private bool _loadingOptions;
    private bool _refreshingStatus;

    public MainWindow()
    {
        InitializeComponent();
        Title = WindowTitle;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ConfigureWindow();

        _state = _stateStore.Load();
        VideosGrid.ItemsSource = _videoItems;
        ImagesGrid.ItemsSource = _imageItems;
        WebGrid.ItemsSource = _webItems;
        VersionText.Text = UpdateService.CurrentVersion;
        SettingsModeText.Text = _updates.IsInstalled ? "Instalado" : "Modo portable";
        UpdateStatusText.Text = $"{UpdateService.CurrentVersion} · Comprobando actualizaciones...";

        PauseBox.ItemsSource = PauseChoices;
        FitBox.ItemsSource = FitChoices;
        ProfileBox.ItemsSource = ProfileChoices;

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

        Closed += (_, _) =>
        {
            _statusTimer.Stop();
            _updateTimer.Stop();
        };

        _ = CheckForUpdatesAsync(silent: true);
    }

    private MonitorInfo? SelectedSingleMonitor =>
        TargetBox.SelectedItem is TargetOption { Monitor: { } monitor } ? monitor : null;

    private IEnumerable<MonitorInfo> SelectedMonitors =>
        SelectedSingleMonitor is { } monitor ? [monitor] : _monitors;

    private string? SelectedCollectionId =>
        (CollectionBox.SelectedItem as Choice<string?>)?.Value;

    // ---- window ---------------------------------------------------------------------------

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
        AutostartSwitch.IsOn = ReadAutostart();
        ProfileBox.SelectedItem = ProfileChoices.First(c => c.Value == _state.Profile);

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

    // ---- library --------------------------------------------------------------------------

    private void AddCard(LibraryItem item)
    {
        var card = new WallpaperItem(item);
        _all.Add(card);
        _ = LoadThumbnailAsync(card);
    }

    private async Task LoadThumbnailAsync(WallpaperItem card)
    {
        try
        {
            var thumbPath = card.Path;
            if (card.Kind == WallpaperKind.Web)
            {
                var resolved = AwpPackage.Resolve(card.Path);
                if (!resolved.Ok || string.IsNullOrEmpty(resolved.Package?.PreviewPath))
                {
                    return;
                }

                thumbPath = resolved.Package.PreviewPath;
            }

            var file = await StorageFile.GetFileFromPathAsync(thumbPath);
            using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 528, ThumbnailOptions.ResizeThumbnail);
            if (thumbnail is { Type: ThumbnailType.Image })
            {
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(thumbnail);
                card.Thumbnail = bitmap;
                if (card.IsActive)
                {
                    RefreshHeroBanner();
                }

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
                    if (card.IsActive)
                    {
                        RefreshHeroBanner();
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            Log.Warn($"No thumbnail for '{Path.GetFileName(card.Path)}': {ex.Message}");
        }
    }

    private void AddFiles(IEnumerable<string> paths)
    {
        var skipped = 0;
        var added = 0;
        string? rejectedReason = null;
        foreach (var path in paths)
        {
            if (MediaFormats.TryGetKind(path, out var kind) && kind == WallpaperKind.Web)
            {
                var check = AwpPackage.Resolve(path);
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
            }
            else if (isNew)
            {
                added++;
                AddCard(item);
                if (SelectedCollectionId is { } colId)
                {
                    _library.AddToCollection(colId, item.Id);
                }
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
                ? "Un archivo no es compatible. Se aceptan imágenes, vídeos y fondos web (.awp/.html)."
                : $"{skipped} archivos no son compatibles. Se aceptan imágenes, vídeos y fondos web (.awp/.html).");
        }
        else if (added > 0)
        {
            Notice.IsOpen = false;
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
            AddFiles(files.Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)));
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
                    paths.AddRange(Directory.EnumerateFiles(folder.Path, "*", options).Where(p => MediaFormats.TryGetKind(p, out _)));
                }
                else if (!string.IsNullOrEmpty(item.Path))
                {
                    paths.Add(item.Path);
                }
            }

            AddFiles(paths);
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

        _library.DeleteCollection(id);
        RefreshCollectionFilter(selectedCollectionId: null);
        RefreshView();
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

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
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

        _state = _stateStore.Load();
        if (item.Kind == WallpaperKind.Web)
        {
            var resolved = AwpPackage.Resolve(item.Path);
            if (!resolved.Ok || resolved.Package is null)
            {
                ShowNotice(resolved.Error ?? "El fondo web no superó la validación de seguridad.");
                return;
            }

            if (!_state.ApprovedWebWallpapers.Contains(item.Path))
            {
                var approved = await PromptWebApprovalAsync(resolved.Package);
                if (!approved)
                {
                    return;
                }

                _state.ApprovedWebWallpapers.Add(item.Path);
            }
        }

        Notice.IsOpen = false;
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
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        _state = _stateStore.Load();
        foreach (var monitor in SelectedMonitors)
        {
            _state.ClearAssignment(monitor.Id, monitor.DeviceName);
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

    private void OnOptionToggled(object sender, RoutedEventArgs e)
    {
        if (_loadingOptions)
        {
            return;
        }

        _state = _stateStore.Load();
        _state.Muted = !SoundSwitch.IsOn;

        var pause = (PauseBox.SelectedItem as Choice<PauseMode>)?.Value;
        var fit = (FitBox.SelectedItem as Choice<FitMode>)?.Value;

        if (SelectedSingleMonitor is { } monitor)
        {
            if (pause is { } p)
            {
                _state.SetMonitorPause(monitor.Id, p == _state.Pause ? null : p);
            }

            if (fit is { } f)
            {
                _state.SetMonitorFit(monitor.Id, f == _state.Fit ? null : f);
            }
        }
        else
        {
            if (pause is { } p)
            {
                _state.Pause = p;
                foreach (var m in _monitors)
                {
                    _state.SetMonitorPause(m.Id, null);
                }
            }

            if (fit is { } f)
            {
                _state.Fit = f;
                foreach (var m in _monitors)
                {
                    _state.SetMonitorFit(m.Id, null);
                }
            }
        }

        SaveStateAndNotifyEngine();
    }

    private void OnOptionSelected(object sender, SelectionChangedEventArgs e) => OnOptionToggled(sender, e);

    private void SaveStateAndNotifyEngine()
    {
        _stateStore.Save(_state);
        _ = IpcClient.SendAsync(new IpcRequest(IpcCommands.Reload));
    }

    // ---- start with Windows ---------------------------------------------------------------

    private static bool ReadAutostart()
    {
        try
        {
            if (Environment.ProcessPath is { } exe && Autostart.Default.RepairPath(exe))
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
            Process.Start(new ProcessStartInfo(exe, EngineHost.CommandLineSwitch) { UseShellExecute = false })?.Dispose();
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
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Path}\"") { UseShellExecute = false })?.Dispose();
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

    // ---- navigation, hero banner, search and filters --------------------------------------

    private void OnNavFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
        {
            _activeFilter = tag;
            _showingSettings = false;
            UpdateNavVisuals();
            RefreshView();
        }
    }

    private void OnNavSettingsClick(object sender, RoutedEventArgs e)
    {
        _showingSettings = !_showingSettings;
        UpdateNavVisuals();
    }

    private void OnSettingsBackClick(object sender, RoutedEventArgs e)
    {
        _showingSettings = false;
        UpdateNavVisuals();
    }

    private void OnSearchToggleClick(object sender, RoutedEventArgs e)
    {
        if (SearchBox.Visibility == Visibility.Visible)
        {
            SearchBox.Text = string.Empty;
            SearchBox.Visibility = Visibility.Collapsed;
            RefreshView();
        }
        else
        {
            if (_showingSettings)
            {
                _showingSettings = false;
                UpdateNavVisuals();
            }

            SearchBox.Visibility = Visibility.Visible;
            SearchBox.Focus(FocusState.Programmatic);
        }
    }

    private void OnHeroChangeClick(object sender, RoutedEventArgs e)
    {
        HeroMonitorSubMenu.Items.Clear();
        if (TargetBox.ItemsSource is IEnumerable<TargetOption> targets)
        {
            var idx = 0;
            foreach (var opt in targets)
            {
                var captured = idx;
                var item = new ToggleMenuFlyoutItem
                {
                    Text = opt.Label,
                    IsChecked = TargetBox.SelectedIndex == idx,
                };
                item.Click += (_, _) =>
                {
                    TargetBox.SelectedIndex = captured;
                    RefreshHeroBanner();
                };
                HeroMonitorSubMenu.Items.Add(item);
                idx++;
            }
        }

        if (sender is FrameworkElement target)
        {
            HeroChangeMenu.ShowAt(target);
        }
    }

    private async void OnHeroPauseClick(object sender, RoutedEventArgs e)
    {
        _manualPaused = !_manualPaused;
        UpdateHeroPauseVisual();
        await IpcClient.SendAsync(new IpcRequest(IpcCommands.SetPaused, Paused: _manualPaused));
    }

    private void UpdateHeroPauseVisual()
    {
        HeroPauseIcon.Glyph = _manualPaused ? "\uE768" : "\uE769";
        HeroPauseText.Text = _manualPaused ? "Reanudar" : "Pausar";
    }

    private void UpdateNavVisuals()
    {
        LibraryView.Visibility = _showingSettings ? Visibility.Collapsed : Visibility.Visible;
        SettingsView.Visibility = _showingSettings ? Visibility.Visible : Visibility.Collapsed;

        var activeFg = (Brush)Application.Current.Resources["StudioInkBrush"];
        var mutedFg = (Brush)Application.Current.Resources["StudioMutedBrush"];
        var activeBg = (Brush)Application.Current.Resources["StudioElevatedBrush"];
        var transparent = new SolidColorBrush(Colors.Transparent);

        (string Tag, TextBlock Label, Border Line)[] tabs =
        [
            ("all", NavAllText, TabLineAll),
            ("favorites", NavFavoritesText, TabLineFavorites),
            ("images", NavImagesText, TabLineImages),
            ("videos", NavVideosText, TabLineVideos),
            ("web", NavWebText, TabLineWeb),
        ];

        foreach (var (tag, label, line) in tabs)
        {
            var selected = !_showingSettings && string.Equals(tag, _activeFilter, StringComparison.Ordinal);
            label.Foreground = selected ? activeFg : mutedFg;
            line.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        }

        NavSettingsButton.Background = _showingSettings ? activeBg : transparent;
        NavSettingsButton.Foreground = _showingSettings ? activeFg : mutedFg;
    }

    private void RefreshHeroBanner()
    {
        WallpaperItem? active = null;
        if (SelectedSingleMonitor is { } single && _state.TryGetAssignment(single.Id, single.DeviceName, out var assignedPath))
        {
            active = _all.FirstOrDefault(i => SamePath(i.Path, assignedPath));
        }

        active ??= _all.FirstOrDefault(i => i.IsActive);
        if (active is null)
        {
            HeroBanner.Visibility = Visibility.Collapsed;
            return;
        }

        HeroBanner.Visibility = Visibility.Visible;
        HeroTitleText.Text = active.Name;
        HeroImage.Source = active.Thumbnail;

        var assignedCount = _monitors.Count(m =>
            _state.TryGetAssignment(m.Id, m.DeviceName, out var p) && SamePath(p, active.Path));
        var scopeLabel = (_monitors.Count, assignedCount) switch
        {
            (> 1, var n) when n >= _monitors.Count => "en todas las pantallas",
            (1, _) => "en pantalla principal",
            (_, 1) => "en 1 pantalla",
            (_, var n) when n > 1 => $"en {n} pantallas",
            _ => "en todas las pantallas",
        };
        var kindLabel = active.Kind switch
        {
            WallpaperKind.Video => "Vídeo",
            WallpaperKind.Web => "Fondo web",
            _ => "Imagen",
        };
        HeroSubtitleText.Text = $"{kindLabel} {scopeLabel}";
        UpdateHeroPauseVisual();
    }

    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => RefreshView();

    private bool Matches(WallpaperItem item)
    {
        var inFilter = _activeFilter switch
        {
            "favorites" => item.IsFavorite,
            "images" => item.Kind == WallpaperKind.Image,
            "videos" => item.Kind == WallpaperKind.Video,
            "web" => item.Kind == WallpaperKind.Web,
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
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.LogsDir}\"") { UseShellExecute = false })?.Dispose();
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
                    UpdateBannerText.Text = $"Actualización disponible · {result.TargetVersion}";
                    UpdateBanner.Visibility = Visibility.Visible;
                    SettingsUpdateDot.Visibility = Visibility.Visible;
                    SettingsInstallUpdateButton.Visibility = Visibility.Visible;
                    break;
                case UpdateCheckStatus.UpToDate:
                    _pendingUpdate = null;
                    UpdateStatusText.Text = result.Message;
                    UpdateBanner.Visibility = Visibility.Collapsed;
                    SettingsUpdateDot.Visibility = Visibility.Collapsed;
                    SettingsInstallUpdateButton.Visibility = Visibility.Collapsed;
                    break;
                case UpdateCheckStatus.Error:
                    if (!silent || UpdateStatusText.Text.Contains("Comprobando", StringComparison.Ordinal))
                    {
                        UpdateStatusText.Text = result.Message;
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

    private async void OnInstallUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_checkingOrUpdating || _pendingUpdate is not { } available)
        {
            return;
        }

        _checkingOrUpdating = true;
        CheckUpdatesButton.IsEnabled = false;
        InstallUpdateButton.IsEnabled = false;
        SettingsInstallUpdateButton.IsEnabled = false;
        UpdateProgressBar.Value = 0;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateBannerProgress.Value = 0;
        UpdateBannerProgress.Visibility = Visibility.Visible;
        UpdateStatusText.Text = "Descargando actualización...";
        UpdateBannerText.Text = $"Descargando {available.TargetVersion}...";

        try
        {
            await _updates.DownloadAndApplyAsync(available, progress =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    UpdateProgressBar.Value = progress;
                    UpdateBannerProgress.Value = progress;
                    UpdateStatusText.Text = $"Descargando actualización... {progress}%";
                    UpdateBannerText.Text = $"Descargando {available.TargetVersion}... {progress}%";
                });
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException)
        {
            Log.Error("Failed to download or apply update", ex);
            UpdateStatusText.Text = "No se pudo descargar la actualización.";
            UpdateBannerText.Text = $"Actualización disponible · {available.TargetVersion}";
            ShowNotice("No se pudo descargar o aplicar la actualización.");
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateBannerProgress.Visibility = Visibility.Collapsed;
            CheckUpdatesButton.IsEnabled = true;
            InstallUpdateButton.IsEnabled = true;
            SettingsInstallUpdateButton.IsEnabled = true;
            _checkingOrUpdating = false;
        }
    }

    // ---- view state -----------------------------------------------------------------------

    private void RefreshView()
    {
        foreach (var item in _all)
        {
            item.IsActive = _state.Assignments.Values.Any(p => SamePath(p, item.Path));
        }

        var visible = _all.Where(Matches).ToList();
        var videos = visible.Where(i => i.Kind == WallpaperKind.Video).ToList();
        var images = visible.Where(i => i.Kind == WallpaperKind.Image).ToList();
        var webs = visible.Where(i => i.Kind == WallpaperKind.Web).ToList();

        SyncObservable(_videoItems, videos);
        SyncObservable(_imageItems, images);
        SyncObservable(_webItems, webs);

        var (libraryEmpty, nothingFound) = (_all.Count == 0, _all.Count > 0 && visible.Count == 0);
        EmptyState.Visibility = libraryEmpty ? Visibility.Visible : Visibility.Collapsed;
        NoResults.Visibility = nothingFound ? Visibility.Visible : Visibility.Collapsed;

        VideosSection.Visibility = !libraryEmpty && videos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        VideosCountText.Text = videos.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var showImagesSection = !libraryEmpty && (images.Count > 0 || (_activeFilter == "all" && !nothingFound) || _activeFilter == "images");
        ImagesSection.Visibility = showImagesSection ? Visibility.Visible : Visibility.Collapsed;
        ImagesCountText.Text = images.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AddImageGhostButton.Visibility = string.IsNullOrWhiteSpace(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        WebSection.Visibility = !libraryEmpty && webs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WebCountText.Text = webs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

        RefreshHeroBanner();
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

        _refreshingStatus = true;
        try
        {
            RefreshMonitors();

            var running = EngineHost.IsRunning();
            IpcResponse? ipc = running ? await IpcClient.SendAsync(new IpcRequest(IpcCommands.Status)) : null;

            var ramMb = ipc is { WorkingSetBytes: > 0 } ? $", {ipc.WorkingSetBytes / (1024 * 1024)} MB" : string.Empty;
            var deepNote = ipc is { DeepSuspendedMonitors: > 0 } ? " · en pausa" : string.Empty;

            StatusDot.Fill = new SolidColorBrush(running ? ColorHelper.FromArgb(255, 74, 222, 128) : ColorHelper.FromArgb(255, 91, 97, 109));
            StatusText.Text = running ? $"Activo{ramMb}{deepNote}" : "Inactivo";

            var sourceProblems = ipc?.Problems ?? _statusStore.Load().Problems;
            var problems = sourceProblems.Where(p => _state.Assignments.Values.Any(a => SamePath(a, p.File))).ToList();
            var message = string.Join(Environment.NewLine, problems.Select(p => _monitors.Count > 1 ? $"Pantalla {p.Monitor}: {p.Message}" : p.Message));
            if (message.Length == 0)
            {
                EngineNotice.IsOpen = false;
            }
            else if (!EngineNotice.IsOpen || EngineNotice.Message != message)
            {
                EngineNotice.Message = message;
                EngineNotice.IsOpen = true;
            }
        }
        finally
        {
            _refreshingStatus = false;
        }
    }

    private void ShowNotice(string message)
    {
        Notice.Message = message;
        Notice.IsOpen = true;
    }

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string file, int index, out nint large, out nint small, uint count);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
}
