using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MCHarbor.Core.Services;
using MCHarbor.Linux.Controls;
using MCHarbor.Linux.Platform;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private readonly AudioPlayer _voice = new();
    private readonly AudioPlayer _sound = new();
    private VideoViewport? _wallpaperVideo;
    private DateTime _lastSound;
    private readonly WallpaperLibraryStore _wallpapers = new(Path.Combine(HarborHost.DataDirectory, "wallpapers"));

    private Task PlayWelcomeVoiceAsync(int index, double volume)
    {
        string[] voices = ["welcome.mp3", "welcome-male.mp3", "welcome-female2.mp3", "welcome-male2.mp3"];
        _voice.Play(Path.Combine(HarborHost.ApplicationDirectory, "Assets", "Voice", voices[Math.Clamp(index, 0, 3)]), volume); return Task.CompletedTask;
    }
    private void PlaySound(string cue)
    {
        if (!OperatingSystem.IsLinux() || HarborHost.GetPreference("soundsEnabled", "true") != "true" || DateTime.UtcNow - _lastSound < TimeSpan.FromMilliseconds(90)) return;
        _lastSound = DateTime.UtcNow;
        try
        {
            var bank = InterfaceSoundbank.TryLoad(Path.Combine(HarborHost.ApplicationDirectory, "Assets", "Audio", "Interface.soundbank")); var bytes = bank?.GetCue(cue); if (bytes is null) return;
            var path = Path.Combine(HarborHost.Paths.Cache, "audio", cue + ".wav"); if (!File.Exists(path)) AtomicFile.Write(path, bytes);
            _sound.Play(path, LauncherService.PreferenceNumber("soundVolume", 48) / 100d);
        }
        catch (Exception error) when (error is IOException or DllNotFoundException or TypeInitializationException) { _model.Status = "音效不可用：" + error.Message; }
    }
    private async Task ShowWelcomeAsync()
    {
        if (HarborHost.GetPreference("performanceMode") == "true") return;
        var duration = double.TryParse(HarborHost.GetPreference("introDuration", "4.8"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) ? Math.Clamp(value, 3.8, 7) : 4.8;
        var layer = new Grid { Background = new SolidColorBrush(Color.Parse("#0C110E")) };
        using var particles = new WelcomeParticles { Duration = duration, Tint = new HarborTheme().Resolve("effects", Color.Parse("#D7F2E1")) }; if (HarborHost.GetPreference("reduceMotion") != "true") layer.Children.Add(particles);
        var text = VStack(FileImage(Path.Combine(HarborHost.ApplicationDirectory, "Assets", "Brand", "Mark.png"), 64, 64),
            Label("欢迎，" + HarborHost.GetPreference("username", "Player"), 51), Secondary("MC Harbor"));
        text.HorizontalAlignment = HorizontalAlignment.Center; text.VerticalAlignment = VerticalAlignment.Center; layer.Children.Add(text);
        var completion = new TaskCompletionSource(); var skip = new Button { Content = "跳过", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(28) };
        skip.Click += (_, _) => completion.TrySetResult(); layer.Children.Add(skip); Grid.SetColumnSpan(layer, 2);
        this.FindControl<Grid>("Root")!.Children.Add(layer);
        try
        {
            if (OperatingSystem.IsLinux() && HarborHost.GetPreference("voiceEnabled", "true") == "true")
                await PlayWelcomeVoiceAsync(LauncherService.PreferenceNumber("welcomeVoice", 0), LauncherService.PreferenceNumber("voiceVolume", 65) / 100d);
            await Task.WhenAny(completion.Task, Task.Delay(TimeSpan.FromSeconds(duration)));
        }
        finally { this.FindControl<Grid>("Root")!.Children.Remove(layer); }
    }
    private void UpdateWallpaper()
    {
        var host = this.FindControl<ContentControl>("WallpaperHost")!;
        UpdateGlassScene();
        host.Content = null; _wallpaperVideo = null; var path = HarborHost.GetPreference("wallpaperFile");
        if (!File.Exists(path)) return;
        if (path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            var video = new VideoViewport(); video.PlaybackError += message => _model.Status = message;
            video.BackdropFrame += frame => { if (ReferenceEquals(_wallpaperVideo, video) && !_model.Launcher.AnyRunning && WindowState != WindowState.Minimized) GlassScene.SetVideoFrame(frame); };
            video.Play(path, true); host.Content = video; _wallpaperVideo = video;
            UpdateVideoPause();
        }
        host.Opacity = Math.Clamp(LauncherService.PreferenceNumber("wallpaperOpacity", 86) / 100d, 0, 1);
    }
    private void UpdateVideoPause() => _wallpaperVideo?.Pause(WindowState == WindowState.Minimized || _model.Launcher.AnyRunning || HarborHost.GetPreference("performanceMode") == "true");
    private void UpdateGlassScene()
    {
        GlassScene.Update(Bounds.Size, HarborHost.GetPreference("appearance") is "2" or "3", HarborHost.GetPreference("wallpaperFile"));
        if (GlassScene.Background is { } image) this.FindControl<Grid>("Root")!.Background = new ImageBrush(image) { Stretch = Stretch.Fill };
    }
    private async Task OpenWallpapersAsync()
    {
        var list = new ListBox { ItemsSource = _wallpapers.Read(), MinWidth = 240, MinHeight = 200,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<WallpaperEntry>((entry, _) => Label(entry?.Name ?? "")) };
        var preview = new ContentControl { MinWidth = 400, MinHeight = 280 }; var name = Input("壁纸名称");
        list.SelectionChanged += (_, _) =>
        {
            preview.Content = null;
            if (list.SelectedItem is not WallpaperEntry entry) return; name.Text = entry.Name;
            var path = _wallpapers.FilePath(entry);
            if (!File.Exists(path)) { preview.Content = Secondary("壁纸文件不存在。可以重新导入或移除此条目。"); return; }
            if (entry.Video) { var video = new VideoViewport { Height = 280 }; video.PlaybackError += message => _model.Status = message; video.Play(path); preview.Content = VStack(video, Row(Action("播放", () => { video.Pause(false); return Task.CompletedTask; }), Action("暂停", () => { video.Pause(true); return Task.CompletedTask; }))); }
            else preview.Content = FileImage(path, 440, 280);
        };
        var layout = new Grid { ColumnDefinitions = new("260,*") }; layout.Children.Add(list); Grid.SetColumn(preview, 1); layout.Children.Add(preview);
        await DialogAsync("壁纸库", VStack(Row(Action("导入图片／视频", async () =>
        {
            var file = await PickFileAsync(".png", ".jpg", ".jpeg", ".bmp", ".mp4"); if (file is null) return;
            var entry = await _wallpapers.ImportAsync(file, Path.GetFileNameWithoutExtension(file)); list.ItemsSource = _wallpapers.Read(); list.SelectedItem = entry;
        }), Action("应用", () =>
        {
            var entry = list.SelectedItem as WallpaperEntry ?? throw new IOException("请选择壁纸。"); HarborHost.SetPreference("wallpaperFile", _wallpapers.FilePath(entry)); UpdateWallpaper(); return Task.CompletedTask;
        }, true), Action("移除", () =>
        {
            var entry = list.SelectedItem as WallpaperEntry ?? throw new IOException("请选择壁纸。"); var path = _wallpapers.FilePath(entry); _wallpapers.Remove(entry);
            if (HarborHost.GetPreference("wallpaperFile") == path) { HarborHost.SetPreference("wallpaperFile", ""); UpdateWallpaper(); }
            list.ItemsSource = _wallpapers.Read(); preview.Content = null; return Task.CompletedTask;
        }), Action("恢复默认背景", () => { HarborHost.SetPreference("wallpaperFile", ""); UpdateWallpaper(); return Task.CompletedTask; })), layout,
            Field("名称", name), Action("重命名", () =>
            {
                var entry = list.SelectedItem as WallpaperEntry ?? throw new IOException("请选择壁纸。"); var updated = _wallpapers.Rename(entry, name.Text ?? ""); list.ItemsSource = _wallpapers.Read(); list.SelectedItem = updated; return Task.CompletedTask;
            })), "关闭"); preview.Content = null;
    }
}
