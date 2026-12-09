using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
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

    private readonly List<WallpaperItem> _all = [];
    private readonly ObservableCollection<WallpaperItem> _items = [];
    private readonly JsonStore<EngineStatus> _statusStore = Stores.Status();
    private readonly Library _library = new(Stores.Library());
    private readonly JsonStore<AppState> _stateStore = Stores.State();
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly IReadOnlyList<MonitorInfo> _monitors = Monitors.Enumerate();
    private AppState _state;
    private WallpaperItem? _menuItem;
    private bool _loadingOptions;

    public MainWindow()
    {
        InitializeComponent();
        Title = WindowTitle;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ConfigureWindow();

        _state = _stateStore.Load();
        Gallery.ItemsSource = _items;
        VersionText.Text = "Prototipo " + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.2");

        var targets = new List<TargetOption>();
        if (_monitors.Count > 1)
        {
            targets.Add(new TargetOption("Todas las pantallas", null));
        }

        targets.AddRange(_monitors.Select(m => new TargetOption(
            $"Pantalla {m.ShortName} · {m.Bounds.Width}×{m.Bounds.Height}{(m.IsPrimary ? " · principal" : string.Empty)}", m)));
        TargetBox.ItemsSource = targets;
        TargetBox.SelectedIndex = 0;

        _loadingOptions = true;
        SoundSwitch.IsOn = !_state.Muted;
        PauseBox.ItemsSource = PauseChoices;
        PauseBox.SelectedItem = PauseChoices.First(c => c.Value == _state.Pause);
        FitBox.ItemsSource = FitChoices;
        FitBox.SelectedItem = FitChoices.First(c => c.Value == _state.Fit);
        AutostartSwitch.IsOn = ReadAutostart();
        _loadingOptions = false;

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

        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();
        Closed += (_, _) => _statusTimer.Stop();
    }

    private IEnumerable<MonitorInfo> SelectedMonitors =>
        TargetBox.SelectedItem is TargetOption { Monitor: { } monitor } ? [monitor] : _monitors;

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
            var file = await StorageFile.GetFileFromPathAsync(card.Path);
            using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 528, ThumbnailOptions.ResizeThumbnail);
            if (thumbnail is null || thumbnail.Type != ThumbnailType.Image)
            {
                return; // only a generic file icon is available: keep the placeholder
            }

            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(thumbnail);
            card.Thumbnail = bitmap;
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
        foreach (var path in paths)
        {
            var item = _library.Add(path, out var isNew);
            if (item is null)
            {
                skipped++;
            }
            else if (isNew)
            {
                added++;
                AddCard(item);
            }
        }

        RefreshView();
        if (skipped > 0)
        {
            ShowNotice(skipped == 1
                ? "Un archivo no es compatible. Se aceptan imágenes y vídeos."
                : $"{skipped} archivos no son compatibles. Se aceptan imágenes y vídeos.");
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
                    paths.AddRange(Directory.EnumerateFiles(folder.Path).Where(p => MediaFormats.TryGetKind(p, out _)));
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

    // ---- applying -------------------------------------------------------------------------

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is WallpaperItem item)
        {
            Apply(item);
        }
    }

    private void Apply(WallpaperItem item)
    {
        if (!File.Exists(item.Path))
        {
            ShowNotice($"No se encuentra «{Path.GetFileName(item.Path)}». ¿Se movió o se borró?");
            return;
        }

        Notice.IsOpen = false;
        _state = _stateStore.Load();
        foreach (var monitor in SelectedMonitors)
        {
            _state.SetAssignment(monitor.Id, monitor.DeviceName, item.Path);
        }

        _stateStore.Save(_state);
        EnsureEngine();
        RefreshView();
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        _state = _stateStore.Load();
        foreach (var monitor in SelectedMonitors)
        {
            _state.ClearAssignment(monitor.Id, monitor.DeviceName);
        }

        _stateStore.Save(_state); // the engine notices and stops by itself when nothing is left
        RefreshView();
    }

    private void OnOptionToggled(object sender, RoutedEventArgs e)
    {
        if (_loadingOptions)
        {
            return;
        }

        _state = _stateStore.Load();
        _state.Muted = !SoundSwitch.IsOn;
        _state.Pause = (PauseBox.SelectedItem as Choice<PauseMode>)?.Value ?? _state.Pause;
        _state.Fit = (FitBox.SelectedItem as Choice<FitMode>)?.Value ?? _state.Fit;
        _stateStore.Save(_state); // the engine is watching this file: it applies the change by itself
    }

    private void OnOptionSelected(object sender, SelectionChangedEventArgs e) => OnOptionToggled(sender, e);

    // ---- start with Windows ---------------------------------------------------------------

    private static bool ReadAutostart()
    {
        try
        {
            // The portable .exe may have been moved since the option was turned on.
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
            ItemMenu.ShowAt(element, new FlyoutShowOptions { Position = e.GetPosition(element) });
            e.Handled = true;
        }
    }

    private void OnMenuApplyClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is { } item)
        {
            Apply(item);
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

        // Only the library entry goes away: the file itself is never touched.
        _library.Remove(item.Id);
        _all.Remove(item);

        _state = _stateStore.Load();
        var devices = _state.Assignments.Where(a => SamePath(a.Value, item.Path)).Select(a => a.Key).ToList();
        if (devices.Count > 0)
        {
            devices.ForEach(d => _state.Assignments.Remove(d));
            _stateStore.Save(_state);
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

    // ---- search and filters ---------------------------------------------------------------

    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => RefreshView();

    private void OnFilterChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) => RefreshView();

    private bool Matches(WallpaperItem item)
    {
        var filter = FilterBar.SelectedItem?.Tag as string;
        var inFilter = filter switch
        {
            "favorites" => item.IsFavorite,
            "images" => item.Kind == WallpaperKind.Image,
            "videos" => item.Kind == WallpaperKind.Video,
            _ => true,
        };
        var query = SearchBox.Text.Trim();
        return inFilter && (query.Length == 0 || item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.LogsDir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.LogsDir}\"") { UseShellExecute = false })?.Dispose();
    }

    // ---- view state -----------------------------------------------------------------------

    private void RefreshView()
    {
        foreach (var item in _all)
        {
            item.IsActive = _state.Assignments.Values.Any(p => SamePath(p, item.Path));
        }

        // Make the visible cards match the search and the filter, touching only what changed.
        var visible = _all.Where(Matches).ToList();
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            if (!visible.Contains(_items[i]))
            {
                _items.RemoveAt(i);
            }
        }

        for (var i = 0; i < visible.Count; i++)
        {
            if (i >= _items.Count || !ReferenceEquals(_items[i], visible[i]))
            {
                _items.Insert(i, visible[i]);
            }
        }

        var (libraryEmpty, nothingFound) = (_all.Count == 0, _all.Count > 0 && visible.Count == 0);
        EmptyState.Visibility = libraryEmpty ? Visibility.Visible : Visibility.Collapsed;
        NoResults.Visibility = nothingFound ? Visibility.Visible : Visibility.Collapsed;
        Gallery.Visibility = libraryEmpty || nothingFound ? Visibility.Collapsed : Visibility.Visible;
        FilterRow.Visibility = libraryEmpty ? Visibility.Collapsed : Visibility.Visible;
        SubtitleText.Text = (_all.Count, visible.Count) switch
        {
            (0, _) => "Añade tus primeros fondos",
            (1, 1) => "1 fondo · haz clic para aplicarlo",
            var (total, shown) when total == shown => $"{total} fondos · haz clic en uno para aplicarlo",
            var (total, shown) => $"{shown} de {total} fondos",
        };
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        var running = EngineHost.IsRunning();
        var active = _monitors.Count(m => _state.TryGetAssignment(m.Id, m.DeviceName, out _));
        StatusDot.Fill = new SolidColorBrush(running ? ColorHelper.FromArgb(255, 74, 222, 128) : ColorHelper.FromArgb(255, 120, 120, 120));
        StatusText.Text = (running, active) switch
        {
            (true, 1) => "Motor activo · fondo en 1 pantalla · puedes cerrar esta ventana",
            (true, > 1) => $"Motor activo · fondo en {active} pantallas · puedes cerrar esta ventana",
            (true, _) => "Motor activo",
            (false, > 0) => "Motor detenido · haz clic en un fondo para volver a activarlo",
            _ => "Sin fondo activo · se muestra el fondo normal de Windows",
        };

        // What the engine could not show (missing codec, damaged or missing file).
        // Only problems about a file that is still assigned: older ones are no longer true.
        var problems = _statusStore.Load().Problems.Where(p => _state.Assignments.Values.Any(a => SamePath(a, p.File))).ToList();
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
