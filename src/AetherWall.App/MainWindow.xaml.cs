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

    private readonly ObservableCollection<WallpaperItem> _items = [];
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
        VersionText.Text = "Prototipo " + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.1");

        var targets = new List<TargetOption>();
        if (_monitors.Count > 1)
        {
            targets.Add(new TargetOption("Todas las pantallas", null));
        }

        targets.AddRange(_monitors.Select(m => new TargetOption(
            $"Pantalla {m.ShortName} · {m.Bounds.Width}×{m.Bounds.Height}{(m.IsPrimary ? " · principal" : string.Empty)}", m.DeviceName)));
        TargetBox.ItemsSource = targets;
        TargetBox.SelectedIndex = 0;

        _loadingOptions = true;
        SoundSwitch.IsOn = !_state.Muted;
        FullscreenSwitch.IsOn = _state.PauseOnFullscreen;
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

    private IEnumerable<string> SelectedDevices =>
        TargetBox.SelectedItem is TargetOption { Device: { } device } ? [device] : _monitors.Select(m => m.DeviceName);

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
        _items.Add(card);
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
        foreach (var device in SelectedDevices)
        {
            _state.Assignments[device] = item.Path;
        }

        _stateStore.Save(_state);
        EnsureEngine();
        RefreshView();
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        _state = _stateStore.Load();
        foreach (var device in SelectedDevices)
        {
            _state.Assignments.Remove(device);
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
        _state.PauseOnFullscreen = FullscreenSwitch.IsOn;
        _stateStore.Save(_state);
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
        _items.Remove(item);

        _state = _stateStore.Load();
        var devices = _state.Assignments.Where(a => SamePath(a.Value, item.Path)).Select(a => a.Key).ToList();
        if (devices.Count > 0)
        {
            devices.ForEach(d => _state.Assignments.Remove(d));
            _stateStore.Save(_state);
        }

        RefreshView();
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.LogsDir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.LogsDir}\"") { UseShellExecute = false })?.Dispose();
    }

    // ---- view state -----------------------------------------------------------------------

    private void RefreshView()
    {
        foreach (var item in _items)
        {
            item.IsActive = _state.Assignments.Values.Any(p => SamePath(p, item.Path));
        }

        EmptyState.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Gallery.Visibility = _items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SubtitleText.Text = _items.Count switch
        {
            0 => "Añade tus primeros fondos",
            1 => "1 fondo · haz clic para aplicarlo",
            _ => $"{_items.Count} fondos · haz clic en uno para aplicarlo",
        };
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        var running = EngineHost.IsRunning();
        var active = _state.Assignments.Count(a => _monitors.Any(m => string.Equals(m.DeviceName, a.Key, StringComparison.OrdinalIgnoreCase)));
        StatusDot.Fill = new SolidColorBrush(running ? ColorHelper.FromArgb(255, 74, 222, 128) : ColorHelper.FromArgb(255, 120, 120, 120));
        StatusText.Text = (running, active) switch
        {
            (true, 1) => "Motor activo · fondo en 1 pantalla · puedes cerrar esta ventana",
            (true, > 1) => $"Motor activo · fondo en {active} pantallas · puedes cerrar esta ventana",
            (true, _) => "Motor activo",
            (false, > 0) => "Motor detenido · haz clic en un fondo para volver a activarlo",
            _ => "Sin fondo activo · se muestra el fondo normal de Windows",
        };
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
