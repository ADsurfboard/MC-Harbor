using Avalonia.Controls;
using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml;
using System.Text.Json.Nodes;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;
using MCHarbor.Linux.Platform;
using MCHarbor.Linux.ViewModels;
using MCHarbor.Linux.Controls;

namespace MCHarbor.Linux;

public sealed partial class MainWindow : Window
{
    private readonly MainViewModel _model = new();
    private StackPanel _navigation = null!;
    private ContentControl _page = null!;
    private Grid _overlay = null!;
    private TextBlock _status = null!;
    private TextBlock _libraryCount = null!;
    private string _section = "游戏";
    private readonly Queue<string> _activationQueue = new();
    private bool _loaded;
    private readonly Stack<Control> _dialogs = new();
    private readonly Dictionary<Control, TaskCompletionSource<bool>> _dialogCompletions = [];
    private readonly List<IDisposable> _pageResources = [];
    private bool _closing;
    private bool _allowClose;
    private bool? _brandLight;
    private readonly HarborGlassCard _sidebarGlass;

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        _sidebarGlass = new HarborGlassCard { Padding = new Thickness(0), CornerRadius = new CornerRadius(0), IsHitTestVisible = false, Child = new Border() };
        this.FindControl<Grid>("Root")!.Children.Insert(1, _sidebarGlass);
        var logo = Path.Combine(HarborHost.ApplicationDirectory, "Assets", "Brand", "Mark.png");
        if (File.Exists(logo)) this.FindControl<Image>("BrandMark")!.Source = new Bitmap(logo);
        DataContext = _model;
        _navigation = this.FindControl<StackPanel>("Navigation")!;
        _page = this.FindControl<ContentControl>("PageHost")!;
        _overlay = this.FindControl<Grid>("Overlay")!;
        _status = this.FindControl<TextBlock>("StatusText")!;
        UpdateAccountBadge();
        foreach (var title in new[] { "游戏", "下载", "模组夹", "账号", "联机", "好友", "设置" })
        {
            var button = Action(title, () => NavigateAsync(title)); button.Classes.Add("nav"); button.Tag = title;
            var row = new Grid { ColumnDefinitions = new("36,*,Auto") }; var icon = HarborIcon(title, 19); icon.HorizontalAlignment = HorizontalAlignment.Left; row.Children.Add(icon);
            var label = Label(title, 14); label.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(label, 1); row.Children.Add(label); button.Content = row;
            if (title == "游戏") { _libraryCount = Secondary("0"); _libraryCount.FontSize = 11; _libraryCount.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(_libraryCount, 2); row.Children.Add(_libraryCount); }
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _navigation.Children.Add(button);
        }
        this.FindControl<Button>("RefreshButton")!.Click += async (_, _) => await Run("刷新", async _ => { _model.Refresh(); await NavigateAsync(_section); });
        this.FindControl<Button>("RefreshButton")!.Content = HarborIcon("刷新", 16);
        this.FindControl<Button>("AccountBadge")!.Click += async (_, _) => await NavigateAsync("账号");
        this.FindControl<Button>("CancelTask")!.Click += (_, _) => _model.CancelTasks();
        _model.PropertyChanged += (_, change) =>
        {
            _status.Text = _model.Status;
            _status.IsVisible = _model.Busy || !_model.Status.EndsWith('…');
            this.FindControl<Button>("CancelTask")!.IsVisible = _model.Busy;
            if (change.PropertyName == nameof(MainViewModel.SelectedAccount)) { UpdateAccountBadge(); _libraryCount.Text = _model.Games.Count.ToString(); }
        };
        _model.DeviceCode += message =>
        {
            var url = S(message, "url"); var code = S(message, "deviceCode");
            _ = DialogAsync("Microsoft 登录", VStack(Label("请在浏览器完成认证，再返回启动器。"), Label(code, 28),
                Action("打开认证页面", () => DesktopIntegration.OpenAsync(url)),
                Action("复制设备码", async () => { if (Clipboard is not null) await Clipboard.SetTextAsync(code); })), "关闭提示");
        };
        Opened += async (_, _) => await Run("读取游戏库", async _ =>
        {
            _model.Refresh(); ApplyTheme(); UpdateWallpaper(); await NavigateAsync("游戏"); _loaded = true;
            while (_activationQueue.TryDequeue(out var id)) ActivateInstance(id);
            if (HarborHost.GetPreference("introEnabled", "true") == "true") await ShowWelcomeAsync();
        });
        Closed += (_, _) => { foreach (var resource in _pageResources) resource.Dispose(); _voice.Dispose(); _sound.Dispose(); _model.Dispose(); };
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) UpdateVideoPause(); };
        SizeChanged += (_, _) => UpdateGlassScene();
        Closing += async (_, args) =>
        {
            if (_allowClose) return;
            args.Cancel = true;
            if (_model.Launcher.AnyRunning) { _model.Status = "游戏仍在运行，请先在游戏内保存并退出。"; return; }
            if (_closing) return; _closing = true;
            this.FindControl<Grid>("Root")!.IsEnabled = false;
            foreach (var completion in _dialogCompletions.Values.ToArray()) completion.TrySetResult(false);
            _dialogCompletions.Clear(); _dialogs.Clear(); PresentDialog();
            _model.CancelTasks(); _friendsLifetime?.Cancel(); _tunnelCancellation?.Cancel();
            _model.Status = "正在取消任务并释放联机进程…";
            try
            {
                await _model.WaitForIdleAsync();
                if (_terracotta is not null) await _terracotta.DisposeAsync();
                if (_sakura is not null) await _sakura.DisposeAsync();
                _allowClose = true; Close();
            }
            catch (Exception error) { _closing = false; this.FindControl<Grid>("Root")!.IsEnabled = true; _model.Status = "关闭前清理未完成：" + error.Message; }
        };
    }

    internal void ActivateInstance(string? id) => Dispatcher.UIThread.Post(() =>
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show(); Activate();
        if (id is null) return;
        if (!_loaded) { _activationQueue.Enqueue(id); return; }
        var game = _model.Games.FirstOrDefault(game => game.Id == id);
        if (game is null) { _model.Status = "当前游戏库没有找到快捷方式对应的实例：" + id; return; }
        _model.SelectedGame = game; _ = Run("快捷启动", ct => LaunchGameAsync(game, null, ct));
    });

    private Task Run(string title, Func<CancellationToken, Task> action) => _model.RunAsync(title, action);
    private Button Action(string text, Func<Task> action, bool prominent = false)
    {
        var button = new Button { Content = text };
        if (prominent) button.Classes.Add("prominent");
        button.Click += async (_, _) => { PlaySound("select"); await Run(text, async _ => await action()); };
        return button;
    }
    private Button TaskAction(string text, Func<CancellationToken, Task> action, bool prominent = false)
    {
        var button = new Button { Content = text }; if (prominent) button.Classes.Add("prominent");
        button.Click += async (_, _) => { PlaySound("select"); await Run(text, action); }; return button;
    }
    private static TextBlock Label(string text, double size = 13)
    {
        var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        if (size >= 20) label.Classes.Add("heading"); return label;
    }
    private static TextBlock Secondary(string text) { var label = Label(text, 12); label.Classes.Add("secondary"); return label; }
    private static StackPanel VStack(params Control[] children)
    { var panel = new StackPanel { Spacing = 12 }; foreach (var child in children) panel.Children.Add(child); return panel; }
    private static WrapPanel Row(params Control[] children)
    { var panel = new WrapPanel(); foreach (var child in children) { child.Margin = new Thickness(0, 0, 8, 8); panel.Children.Add(child); } return panel; }
    private static HarborGlassCard Card(Control content)
    { var card = new HarborGlassCard { Child = content }; card.Classes.Add("glass"); return card; }
    private static ScrollViewer Scroll(Control content)
    {
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        scroll.ScrollChanged += (_, _) => GlassScene.Invalidate(); return scroll;
    }
    private static TextBox Input(string hint, string text = "", bool secret = false) =>
        new() { PlaceholderText = hint, Text = text, PasswordChar = secret ? '●' : '\0' };
    private static Control Field(string label, Control input) => VStack(Secondary(label), input);
    private static ComboBox Choices(IEnumerable<string> values, int selected = 0) => new() { ItemsSource = values.ToArray(), SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch };
    private static string S(JsonNode? node, string key) => node?[key]?.ToString() ?? "";
    private static JsonObject[] Rows(JsonObject value, string key) => (value[key] as JsonArray ?? []).OfType<JsonObject>().ToArray();
    private static string GameName(GameInstance game) => InstancePreferences.Get(game, "name") is { Length: > 0 } name ? name : game.Id;
    private static string GameIcon(GameInstance game) => InstancePreferences.Get(game, "icon") is { Length: > 0 } icon ? icon : game.IconPath ?? Path.Combine(HarborHost.ApplicationDirectory, "Assets", "Loaders", game.Loader == "vanilla" ? "grass.png" : game.Loader + ".png");

    private async Task NavigateAsync(string section)
    {
        foreach (var resource in _pageResources) resource.Dispose(); _pageResources.Clear();
        _section = section; this.FindControl<TextBlock>("SectionTitle")!.Text = section;
        PlaySound("navigate");
        foreach (var button in _navigation.Children.OfType<Button>()) button.Classes.Set("selected", Equals(button.Tag, section));
        _page.Content = section switch
        {
            "游戏" => LibraryPage(), "下载" => DownloadsPage(), "模组夹" => CollectionsPage(), "账号" => AccountsPage(),
            "好友" => FriendsPage(), "联机" => MultiplayerPage(), "设置" => SettingsPage(), _ => LibraryPage()
        };
        await Task.CompletedTask;
    }

    private async Task<bool> DialogAsync(string title, Control content, string primary = "确定", Func<Task<bool>>? accept = null, bool workspace = false)
    {
        var completion = new TaskCompletionSource<bool>();
        var error = Secondary(""); error.Foreground = Brushes.Orange;
        var yes = new Button { Content = primary }; yes.Classes.Add("prominent");
        var no = new Button { Content = "取消" };
        var panel = new Grid { RowDefinitions = new("Auto,*,Auto"), MaxWidth = 1080, MaxHeight = Math.Max(420, Bounds.Height - 96) };
        var heading = Label(title, 26); heading.Margin = new Thickness(0, 0, 0, 18);
        heading.IsVisible = !workspace; no.IsVisible = !workspace;
        panel.Children.Add(heading); var body = workspace ? content : Scroll(content); Grid.SetRow(body, 1); panel.Children.Add(body);
        var buttons = Row(no, yes); buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var footer = VStack(error, buttons); footer.Margin = new Thickness(0, 18, 0, 0); Grid.SetRow(footer, 2); panel.Children.Add(footer);
        var frame = Card(panel); frame.CornerRadius = new CornerRadius(28); frame.Padding = new Thickness(28);
        frame.BackdropOverride = GlassScene.Capture(this.FindControl<Grid>("Root")!);
        frame.MinWidth = 420; frame.MaxWidth = Math.Max(420, Bounds.Width - 70); frame.HorizontalAlignment = HorizontalAlignment.Center; frame.VerticalAlignment = VerticalAlignment.Center;
        void ResizeDialog()
        {
            var size = ClientSize;
            frame.MaxWidth = Math.Max(420, size.Width - 70); frame.MaxHeight = Math.Max(420, size.Height - 80);
            panel.MaxHeight = frame.MaxHeight - frame.Padding.Top - frame.Padding.Bottom;
            if (workspace) content.Height = Math.Max(300, panel.MaxHeight - 80);
        }
        EventHandler<AvaloniaPropertyChangedEventArgs> resized = (_, change) => { if (change.Property == ClientSizeProperty || change.Property == BoundsProperty) ResizeDialog(); };
        PropertyChanged += resized; ResizeDialog();
        _dialogs.Push(frame); _dialogCompletions[frame] = completion; PresentDialog();
        void Close(bool result)
        {
            var keep = _dialogs.Where(dialog => !ReferenceEquals(dialog, frame)).Reverse().ToArray();
            _dialogs.Clear(); foreach (var dialog in keep) _dialogs.Push(dialog);
            _dialogCompletions.Remove(frame); PresentDialog(); completion.TrySetResult(result);
        }
        var submitting = false;
        no.Click += (_, _) => { if (submitting) { _model.CancelTasks(); error.Text = "正在取消任务…"; } else Close(false); };
        yes.Click += async (_, _) =>
        {
            yes.IsEnabled = false; submitting = true; error.Text = "";
            try
            {
                var accepted = accept is null;
                var succeeded = accept is null || await _model.RunAsync(title, async _ => accepted = await accept());
                if (succeeded && accepted) Close(true);
                else error.Text = succeeded ? "尚未完成，请检查状态或修改后重试。" : _model.Status;
            }
            catch (Exception failure) { error.Text = failure.Message; }
            finally { yes.IsEnabled = true; submitting = false; }
        };
        try { return await completion.Task; }
        finally { PropertyChanged -= resized; frame.BackdropOverride?.Dispose(); frame.BackdropOverride = null; }
    }
    private void PresentDialog()
    {
        _overlay.Children.Clear();
        if (_dialogs.TryPeek(out var current)) { _overlay.Children.Add(current); _overlay.IsVisible = true; }
        else _overlay.IsVisible = false;
        var modal = _dialogs.Count > 0;
        _page.IsEnabled = _navigation.IsEnabled = !modal;
        _page.Effect = modal && HarborHost.GetPreference("performanceMode") != "true" ? new BlurEffect { Radius = 14 } : null;
        _page.RenderTransformOrigin = RelativePoint.Center;
        _page.RenderTransform = modal && HarborHost.GetPreference("performanceMode") != "true" ? new ScaleTransform(0.987, 0.987) : null;
    }
    private async Task<string?> PickFileAsync(params string[] extensions)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false, FileTypeFilter = extensions.Length == 0 ? null : [new("支持的文件") { Patterns = extensions.Select(extension => "*" + extension).ToArray() }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }
    private async Task<string?> PickFolderAsync()
    {
        var rows = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false });
        return rows.FirstOrDefault()?.TryGetLocalPath();
    }
    private async Task<string?> SaveFileAsync(string name)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = name, ShowOverwritePrompt = true });
        return file?.TryGetLocalPath();
    }
    private static Image FileImage(string? path, double width, double height)
    {
        var image = new Image { Width = width, Height = height, Stretch = Stretch.UniformToFill };
        void Load()
        {
            try
            {
                if (path is not null && File.Exists(path)) { using var input = File.OpenRead(path); image.Source = Bitmap.DecodeToWidth(input, Math.Max(1, (int)(width * 2))); }
            }
            catch (Exception error) when (error is IOException or ArgumentException) { }
        }
        Load(); image.AttachedToVisualTree += (_, _) => { if (image.Source is null) Load(); };
        image.DetachedFromVisualTree += (_, _) => { var bitmap = image.Source as IDisposable; image.Source = null; bitmap?.Dispose(); };
        return image;
    }
}
