using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using TinyBattery.Abstractions.Devices;
using TinyBattery.Abstractions.Importing;
using TinyBattery.Abstractions.Paths;
using TinyBattery.Abstractions.Plugins;
using TinyBattery.Abstractions.Registry;
using TinyBattery.Abstractions.Settings;
using TinyBattery.Abstractions.Startup;
using TinyBattery.Abstractions.State;
using TinyBattery.Abstractions.Themes;
using TinyBattery.App.Hosting;
using TinyBattery.App.Rendering;
using TinyBattery.App.Tray;

namespace TinyBattery.App.Views;

public partial class SettingsWindow : Window
{
    private static readonly Brush GoodBrush = FrozenBrush("#2F9E64");
    private static readonly Brush WarningBrush = FrozenBrush("#C08A1E");
    private static readonly Brush DangerBrush = FrozenBrush("#C24B4B");
    private static readonly Brush MutedBrush = FrozenBrush("#8C8C8C");

    private readonly IDeviceDefinitionStore _definitions;
    private readonly IIconThemeStore _themes;
    private readonly IPluginAssetCatalog _plugins;
    private readonly IAppPaths _paths;
    private readonly IBatteryIconService _icons;
    private readonly IBatteryIconRendererFactory _renderers;
    private readonly IBatteryStateStore _state;
    private readonly IUserSettingsStore _settings;
    private readonly IAutoStartService _autoStart;
    private readonly ITrayPresenter _tray;
    private readonly IPackageImporter _packageImporter;
    private readonly IAppRestartService _restart;
    private readonly IServiceProvider _services;

    private AboutWindow? _aboutWindow;
    private bool _updating;
    private bool _subscribed;

    public SettingsWindow(
        IDeviceDefinitionStore definitions,
        IIconThemeStore themes,
        IPluginAssetCatalog plugins,
        IAppPaths paths,
        IBatteryIconService icons,
        IBatteryIconRendererFactory renderers,
        IBatteryStateStore state,
        IUserSettingsStore settings,
        IAutoStartService autoStart,
        ITrayPresenter tray,
        IPackageImporter packageImporter,
        IAppRestartService restart,
        IServiceProvider services)
    {
        _definitions = definitions;
        _themes = themes;
        _plugins = plugins;
        _paths = paths;
        _icons = icons;
        _renderers = renderers;
        _state = state;
        _settings = settings;
        _autoStart = autoStart;
        _tray = tray;
        _packageImporter = packageImporter;
        _restart = restart;
        _services = services;
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _state.Updated += OnStateUpdated;
            _subscribed = true;
        }

        await RefreshAsync();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_subscribed)
        {
            _state.Updated -= OnStateUpdated;
            _subscribed = false;
        }
    }

    private async Task RefreshAsync()
    {
        _updating = true;
        try
        {
            await _definitions.ReloadAsync(CancellationToken.None);
            await _themes.ReloadAsync(CancellationToken.None);
            await BuildThemesAsync();
            BuildLiveDevices();
            BuildSlots();
            BuildDefinitionSummary();
            UpdatePluginDirectoryDisplay();
            AutoStartCheckBox.IsChecked = _autoStart.IsEnabled;
            UpdateDiagnostics();
        }
        catch (Exception exception)
        {
            ShowStatus([exception.Message], success: false);
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task BuildThemesAsync()
    {
        var rows = _themes.Themes
            .Where(theme => theme.IsSelectable)
            .Select(theme => CreateThemeRow(theme))
            .ToArray();
        ThemeList.ItemsSource = rows;

        var selected = rows.FirstOrDefault(row => string.Equals(
            row.Descriptor.Id,
            _themes.Selected.Id,
            StringComparison.OrdinalIgnoreCase));
        if (selected is null && rows.Length > 0)
        {
            selected = rows[0];
            await _themes.SelectAsync(selected.Descriptor.Id, CancellationToken.None);
        }

        ThemeList.SelectedItem = selected;

        if (selected is not null)
        {
            ApplyThemeDetail(selected.Descriptor);
        }
        else
        {
            ShowEmptyThemeState();
        }
    }

    private void ShowEmptyThemeState()
    {
        ThemePreview.Source = FromDefaultIcon(80);
        HeaderIcon.Source = FromDefaultIcon(32);
        ThemeNameText.Text = "未安装 SVG 主题";
        ThemeDescriptionText.Text = "导入 .tbpack，或把主题文件夹放入 themes 目录。";
        ThemeMetaText.Text = "托盘当前使用程序默认图标";
        Icon = FromDefaultIcon(32);
    }

    private ThemeRow CreateThemeRow(IconThemeDescriptor theme)
    {
        var subtitle = $"SVG · {theme.SlotCount} 个槽位"
            + (string.IsNullOrWhiteSpace(theme.Author)
                ? string.Empty
                : $" · {theme.Author}");
        return new ThemeRow(
            theme,
            theme.DisplayName,
            subtitle,
            RenderThemePreview(theme, 32));
    }

    private void ApplyThemeDetail(IconThemeDescriptor theme)
    {
        var isFallback = string.Equals(
            theme.Id,
            IconThemeDescriptor.FallbackId,
            StringComparison.OrdinalIgnoreCase);

        ThemePreview.Source = RenderThemePreview(theme, 80);
        HeaderIcon.Source = RenderThemePreview(theme, 32);
        ThemeNameText.Text = isFallback ? "程序默认图标" : theme.DisplayName;
        ThemeDescriptionText.Text = isFallback
            ? "没有可用的图标主题时，托盘显示这个内置图标。"
            : theme.Description ?? "这个主题没有提供描述。";

        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(theme.Version))
        {
            meta.Add($"版本 {theme.Version}");
        }

        if (!string.IsNullOrWhiteSpace(theme.Author))
        {
            meta.Add($"作者 {theme.Author}");
        }

        meta.Add(isFallback ? "程序内置" : KindLabel(theme.Kind));
        meta.Add($"{theme.SlotCount} 个槽位");
        ThemeMetaText.Text = string.Join(" · ", meta);

        var appIcon = LoadImage(theme.AppIconPath);
        Icon = appIcon ?? FromDefaultIcon(32);
    }

    private ImageSource? RenderThemePreview(IconThemeDescriptor theme, int size)
    {
        if (theme.Kind == IconThemeKind.ImageSet
            && !string.IsNullOrWhiteSpace(theme.PreviewPath))
        {
            var preview = LoadImage(theme.PreviewPath);
            if (preview is not null)
            {
                return preview;
            }
        }

        if (string.Equals(
                theme.Id,
                IconThemeDescriptor.FallbackId,
                StringComparison.OrdinalIgnoreCase))
        {
            return FromDefaultIcon(size);
        }

        try
        {
            using var renderer = _renderers.Create(theme);
            using var icon = renderer.Render(SampleFrame(theme), size);
            return FromIcon(icon);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static BatteryIconFrame SampleFrame(IconThemeDescriptor theme)
    {
        var slots = theme.Slots
            .Select((slot, index) => new BatteryIconSlotState(
                slot.Id,
                Math.Max(20, 92 - index * 23),
                IsCharging: false,
                IsAvailable: true))
            .ToArray();
        return slots.Length == 0
            ? BatteryIconFrame.Single(new BatteryIconState(80))
            : new BatteryIconFrame(slots);
    }

    private void BuildLiveDevices()
    {
        var snapshots = _state.Snapshot()
            .OrderBy(snapshot => snapshot.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        DeviceList.ItemsSource = snapshots.Select(CreateDeviceRow).ToArray();
        LiveCountText.Text = snapshots.Length == 0
            ? "未检测到设备"
            : $"{snapshots.Length} 个设备";
    }

    private void BuildSlots()
    {
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            var theme = _themes.Selected;
            if (!theme.IsSelectable)
            {
                SlotPanel.Children.Clear();
                DeviceCountText.Text = "未安装主题";
                DeviceHintText.Text = "安装 SVG 主题后可配置显示设备";
                return;
            }

            var snapshots = _state.Snapshot()
                .OrderBy(snapshot => snapshot.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var options = new List<DeviceOption>
            {
                new(null, "自动选择"),
            };
            options.AddRange(snapshots.Select(snapshot => new DeviceOption(
                snapshot.LogicalDeviceId,
                BuildOptionLabel(snapshot))));

            var ids = _settings.Current.DisplayDeviceIds;
            SlotPanel.Children.Clear();
            for (var index = 0; index < theme.Slots.Count; index++)
            {
                var slot = theme.Slots[index];
                var assigned = index < ids.Count
                    ? ids[index]
                    : null;
                if (!string.IsNullOrWhiteSpace(assigned)
                    && options.All(option => !string.Equals(
                        option.Id,
                        assigned,
                        StringComparison.OrdinalIgnoreCase)))
                {
                    options.Add(new DeviceOption(assigned, $"{assigned}（未连接）"));
                }

                var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                row.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(104),
                });
                row.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                });

                var label = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(slot.Label)
                        ? $"设备 {index + 1}"
                        : slot.Label,
                    FontSize = 12.5,
                    Foreground = (Brush)FindResource("TextSecondaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Grid.SetColumn(label, 0);
                row.Children.Add(label);

                var combo = new ComboBox
                {
                    Style = (Style)FindResource("SoftComboBox"),
                    ItemsSource = options,
                    ItemTemplate = (DataTemplate)FindResource("DisplayNameTemplate"),
                    SelectedValuePath = nameof(DeviceOption.Id),
                    Height = 31,
                    Margin = new Thickness(6, 0, 0, 0),
                };
                AutomationProperties.SetName(
                    combo,
                    label.Text);
                Grid.SetColumn(combo, 1);
                if (string.IsNullOrWhiteSpace(assigned))
                {
                    combo.SelectedIndex = 0;
                }
                else
                {
                    combo.SelectedValue = assigned;
                }

                var slotIndex = index;
                combo.SelectionChanged += async (_, _) =>
                    await SaveSlotAsync(slotIndex, combo.SelectedValue as string);
                row.Children.Add(combo);
                SlotPanel.Children.Add(row);
            }

            DeviceCountText.Text = $"{theme.SlotCount} 个槽位";
            DeviceHintText.Text = theme.SlotCount <= 1
                ? "选择托盘图标显示的设备；自动选择会跟随最低电量设备"
                : $"此主题固定显示 {theme.SlotCount} 个设备，未分配的槽位显示为未知";
        }
        finally
        {
            _updating = wasUpdating;
        }
    }

    private async Task SaveSlotAsync(int index, string? deviceId)
    {
        if (_updating)
        {
            return;
        }

        try
        {
            var ids = _settings.Current.DisplayDeviceIds;
            while (ids.Count <= index)
            {
                ids.Add(string.Empty);
            }

            ids[index] = deviceId ?? string.Empty;
            _settings.Current.PrimaryDeviceId = ids.FirstOrDefault(
                id => !string.IsNullOrWhiteSpace(id));
            await _settings.SaveAsync(_settings.Current, CancellationToken.None);
            _tray.Refresh();
        }
        catch (Exception exception)
        {
            ShowStatus([exception.Message], success: false);
        }
    }

    private static string BuildOptionLabel(DeviceSnapshot snapshot)
    {
        var percent = snapshot.Battery?.Percent is int value
            ? $" · {value}%"
            : snapshot.Battery?.VoltageMv is double voltage
                ? $" · {voltage / 1000:0.00} V"
                : string.Empty;
        var state = snapshot.State switch
        {
            DeviceConnectionState.Connected => string.Empty,
            DeviceConnectionState.Asleep => " · 休眠",
            DeviceConnectionState.AccessDenied => " · 被占用",
            DeviceConnectionState.Unreachable => " · 未连接",
            DeviceConnectionState.Faulted => " · 读取失败",
            _ => string.Empty,
        };
        return $"{snapshot.DisplayName}{percent}{state}";
    }

    private static DeviceRow CreateDeviceRow(DeviceSnapshot snapshot)
    {
        var battery = snapshot.Battery;
        var percent = battery?.Percent;
        var percentText = percent is int value
            ? $"{value}%"
            : battery?.VoltageMv is double voltage
                ? $"{voltage / 1000:0.00} V"
                : "--";
        var accent = percent switch
        {
            >= 60 => GoodBrush,
            >= 20 => WarningBrush,
            not null => DangerBrush,
            _ => MutedBrush,
        };

        var details = new List<string> { StateLabel(snapshot.State) };
        details.AddRange(battery?.Charging switch
        {
            ChargingState.Charging => ["充电中"],
            ChargingState.Full => ["已充满"],
            ChargingState.Error => ["电池异常"],
            _ => Array.Empty<string>(),
        });
        if (snapshot.IsStale)
        {
            details.Add("数据未更新");
        }

        return new DeviceRow(
            snapshot.LogicalDeviceId,
            snapshot.DisplayName,
            string.Join(" · ", details),
            percentText,
            accent);
    }

    private void BuildDefinitionSummary()
    {
        DefinitionCountText.Text =
            $"已安装 {_definitions.Definitions.Count} 个设备定义（后台匹配用，不单独展示）";
    }

    private async void ThemeList_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (_updating || ThemeList.SelectedItem is not ThemeRow row)
        {
            return;
        }

        try
        {
            await _themes.SelectAsync(row.Descriptor.Id, CancellationToken.None);
            ApplyThemeDetail(row.Descriptor);
            BuildSlots();
            _tray.Refresh();
            UpdateDiagnostics();
        }
        catch (Exception exception)
        {
            ShowStatus([exception.Message], success: false);
        }
    }

    private void OnStateUpdated(object? sender, DeviceSnapshot snapshot)
    {
        var dispatcher = Application.Current.Dispatcher;
        if (dispatcher.CheckAccess())
        {
            RefreshDevicesQuietly();
        }
        else
        {
            dispatcher.BeginInvoke(RefreshDevicesQuietly);
        }
    }

    private void RefreshDevicesQuietly()
    {
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            BuildLiveDevices();
            BuildSlots();
        }
        finally
        {
            _updating = wasUpdating;
        }
    }

    private void OpenPluginFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = GetEffectivePluginDirectory();
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{directory}\"",
                UseShellExecute = false,
            });
            ShowStatus([$"已打开插件目录：{directory}"], success: true);
        }
        catch (Exception exception)
        {
            ShowStatus([exception.Message], success: false);
        }
    }

    private async void ChoosePluginFolder_Click(object sender, RoutedEventArgs e)
    {
        var current = GetEffectivePluginDirectory();
        var dialog = new OpenFolderDialog
        {
            Title = "选择插件目录",
            Multiselect = false,
        };
        if (Directory.Exists(current))
        {
            dialog.InitialDirectory = current;
        }

        if (dialog.ShowDialog(this) == true)
        {
            await SavePluginDirectoryAsync(dialog.FolderName);
        }
    }

    private async void ResetPluginFolder_Click(object sender, RoutedEventArgs e)
    {
        await SavePluginDirectoryAsync(null);
    }

    private async Task SavePluginDirectoryAsync(string? directory)
    {
        try
        {
            var previousDirectory = GetEffectivePluginDirectory();
            var normalized = string.IsNullOrWhiteSpace(directory)
                ? null
                : Path.GetFullPath(directory.Trim());
            _settings.Current.PluginDirectory = normalized;
            await _settings.SaveAsync(_settings.Current, CancellationToken.None);
            UpdatePluginDirectoryDisplay();
            var effectiveDirectory = GetEffectivePluginDirectory();
            if (string.Equals(
                    previousDirectory,
                    effectiveDirectory,
                    StringComparison.OrdinalIgnoreCase))
            {
                ShowStatus([$"插件目录未变化：{effectiveDirectory}"], success: true);
                return;
            }

            ShowStatus(
                [
                    normalized is null
                        ? $"已恢复默认插件目录：{effectiveDirectory}"
                        : $"插件目录已设为：{normalized}",
                    "插件目录已更改，正在自动重启应用…",
                ],
                success: true);
            await _restart.RestartAsync(reopenSettings: true);
        }
        catch (Exception exception)
        {
            ShowStatus([exception.Message], success: false);
        }
    }

    private async void Restart_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ShowStatus(["正在重启应用…"], success: true);
            await _restart.RestartAsync(reopenSettings: true);
        }
        catch (Exception exception)
        {
            ShowStatus([exception.Message], success: false);
        }
    }

    private string GetEffectivePluginDirectory() =>
        TinyBattery.Infrastructure.Plugins.PluginDirectories.Resolve(
            _paths,
            _settings.Current.PluginDirectory)[0];

    private void UpdatePluginDirectoryDisplay()
    {
        var path = GetEffectivePluginDirectory();
        if (PluginDirectoryText is null)
        {
            return;
        }

        PluginDirectoryText.Text = path;
        PluginDirectoryText.ToolTip = path;
    }

    private async void ImportPackage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入主题或设备",
            Filter = "TinyBattery 包 (*.tbpack;*.zip;*.tbtheme)|*.tbpack;*.zip;*.tbtheme|"
                + "JSON (*.json)|*.json|所有文件 (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var result = await _packageImporter.ImportAsync(
            dialog.FileName,
            new ImportOptions(
                OverwriteCheckBox.IsChecked == true,
                Source: dialog.FileName),
            CancellationToken.None);
        await ShowImportResultAsync(result);
    }

    private async Task ShowImportResultAsync(ImportResult result)
    {
        await RefreshAsync();
        var lines = new List<string>
        {
            result.Success ? "导入成功：" : "导入失败：",
        };
        lines.AddRange(result.InstalledPaths);
        lines.AddRange(result.Diagnostics);
        ShowStatus(lines, result.Success);
    }

    private void UpdateDiagnostics()
    {
        var lines = new List<string>();
        lines.AddRange(_plugins.Diagnostics.Select(diagnostic =>
            $"插件 {diagnostic.Source}: {diagnostic.Message}"));
        lines.AddRange(_definitions.Diagnostics.Select(diagnostic =>
            $"{diagnostic.Source}: {string.Join("; ", diagnostic.Errors)}"));
        lines.AddRange(_themes.Diagnostics.Select(diagnostic =>
            $"{diagnostic.Source}: {string.Join("; ", diagnostic.Errors)}"));

        if (_plugins.DeviceDefinitionPaths.Count == 0
            && _plugins.ThemeManifestPaths.Count == 0
            && _plugins.ThemePlugins.Count == 0
            && _plugins.Protocols.Count == 0)
        {
            lines.Add("未加载任何插件。请把插件文件夹放入 plugins 目录后重启应用。");
        }

        if (lines.Count == 0)
        {
            DiagnosticsText.Foreground = GoodBrush;
            DiagnosticsText.Text = "配置全部有效。";
            return;
        }

        DiagnosticsText.Foreground = DangerBrush;
        DiagnosticsText.Text = string.Join(Environment.NewLine, lines);
    }

    private void ShowStatus(IEnumerable<string> lines, bool success)
    {
        DiagnosticsText.Foreground = success ? GoodBrush : DangerBrush;
        DiagnosticsText.Text = string.Join(Environment.NewLine, lines);
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    private async void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        var enabled = AutoStartCheckBox.IsChecked == true;
        try
        {
            _autoStart.SetEnabled(enabled);
            _settings.Current.StartWithWindows = enabled;
            await _settings.SaveAsync(_settings.Current, CancellationToken.None);
            ShowStatus(
                [enabled ? "已启用开机自启。" : "已关闭开机自启。"],
                success: true);
        }
        catch (Exception exception)
        {
            AutoStartCheckBox.IsChecked = _autoStart.IsEnabled;
            ShowStatus([exception.Message], success: false);
        }
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        if (_aboutWindow is null)
        {
            _aboutWindow = _services.GetRequiredService<AboutWindow>();
            _aboutWindow.Owner = this;
            _aboutWindow.Closed += (_, _) => _aboutWindow = null;
            _aboutWindow.Show();
        }

        _aboutWindow.Activate();
    }

    private void OnTitleBarMouseLeftButtonDown(
        object sender,
        MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private static string StateLabel(DeviceConnectionState state) => state switch
    {
        DeviceConnectionState.Discovered => "已发现",
        DeviceConnectionState.Opening => "正在连接",
        DeviceConnectionState.Connected => "已连接",
        DeviceConnectionState.Asleep => "休眠",
        DeviceConnectionState.Unreachable => "未连接",
        DeviceConnectionState.AccessDenied => "被其他程序占用",
        DeviceConnectionState.Faulted => "读取失败",
        DeviceConnectionState.Disabled => "已禁用",
        _ => "未知状态",
    };

    private static string KindLabel(IconThemeKind kind) => kind switch
    {
        IconThemeKind.Classic => "经典矢量",
        IconThemeKind.ImageSet => "图片集",
        IconThemeKind.Svg => "SVG",
        IconThemeKind.Plugin => "插件主题",
        _ => "未知类型",
    };

    private ImageSource FromDefaultIcon(int size)
    {
        using var icon = _icons.GetDefaultIcon(size);
        return FromIcon(icon);
    }

    private static ImageSource FromIcon(System.Drawing.Icon icon)
    {
        var source = Imaging.CreateBitmapSourceFromHIcon(
            icon.Handle,
            Int32Rect.Empty,
            BitmapSizeOptions.FromEmptyOptions());
        source.Freeze();
        return source;
    }

    private static ImageSource? LoadImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Brush FrozenBrush(string color)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
        brush.Freeze();
        return brush;
    }

    private sealed record ThemeRow(
        IconThemeDescriptor Descriptor,
        string Name,
        string Subtitle,
        ImageSource? Preview)
    {
        public override string ToString() => Name;
    }

    private sealed record DeviceRow(
        string? DeviceId,
        string Title,
        string Detail,
        string Percent,
        Brush Accent);

    private sealed record DeviceOption(string? Id, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }
}
