using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.LogicalTree;
using MCHarbor.Core.Services;
using MCHarbor.Linux.Platform;
using MCHarbor.Linux.Controls;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private Control SettingsPage()
    {
        var search = Input("搜索设置"); var groups = new StackPanel { Spacing = 22 };
        var appearance = Choices(["通透", "深色", "浅色", "主题"], int.TryParse(HarborHost.GetPreference("appearance", "0"), out var mode) ? mode : 0);
        appearance.IsVisible = false;
        var color = Input("主题色", HarborHost.GetPreference("themeHex", "#29825B"));
        var clarity = new Slider { Minimum = 0, Maximum = 100, Value = LauncherService.PreferenceNumber("glassClarity", 82) };
        var frost = Toggle("磨砂玻璃", "frostedGlass"); var reduce = Toggle("减少动态效果", "reduceMotion"); var performance = Toggle("独家优化", "performanceMode");
        clarity.IsEnabled = frost.IsChecked != true; frost.IsCheckedChanged += (_, _) => clarity.IsEnabled = frost.IsChecked != true;
        var opacity = new Slider { Minimum = 0, Maximum = 100, Value = LauncherService.PreferenceNumber("wallpaperOpacity", 86) };
        var wallpaperBlur = new Slider { Minimum = 0, Maximum = 18, Value = LauncherService.PreferenceNumber("wallpaperBlur", 0) };
        var backdropBlur = new Slider { Minimum = 4, Maximum = 40, Value = LauncherService.PreferenceNumber("backdropBlur", 36) };
        var previewPending = false;
        var previewActive = false; var savePreview = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        void FlushPreview()
        {
            savePreview.Stop();
            if (GlassScene.Preview is { } values) { HarborHost.SetPreferences(values); GlassScene.Preview = null; }
        }
        savePreview.Tick += (_, _) => FlushPreview();
        groups.AttachedToVisualTree += (_, _) => previewActive = true;
        groups.DetachedFromVisualTree += (_, _) => { previewActive = false; FlushPreview(); };
        void Preview()
        {
            if (previewPending) return; previewPending = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                previewPending = false;
                if (!previewActive) return;
                GlassScene.Preview = new Dictionary<string, string> { ["glassClarity"] = ((int)clarity.Value).ToString(), ["wallpaperOpacity"] = ((int)opacity.Value).ToString(), ["wallpaperBlur"] = ((int)wallpaperBlur.Value).ToString(), ["backdropBlur"] = ((int)backdropBlur.Value).ToString() };
                if (_wallpaperVideo is not null) this.FindControl<ContentControl>("WallpaperHost")!.Opacity = opacity.Value / 100;
                UpdateGlassScene(); savePreview.Stop(); savePreview.Start();
            }, Avalonia.Threading.DispatcherPriority.Background);
        }
        foreach (var slider in new[] { clarity, opacity, wallpaperBlur, backdropBlur }) slider.ValueChanged += (_, _) => Preview();
        var previews = new Grid { ColumnDefinitions = new("*,*,*,*"), ColumnSpacing = 12 };
        var modes = new[] { "通透", "深色", "浅色", "主题" }; var fills = new[] { "#405C7D6D", "#111A16", "#EBF2EE", "#295B43" };
        for (var i = 0; i < modes.Length; i++)
        {
            var index = i;
            var sample = new Grid { ColumnDefinitions = new("23,*"), Height = 62, Background = new SolidColorBrush(Color.Parse(fills[i])) };
            sample.Children.Add(new Border { Background = new SolidColorBrush(Color.Parse("#307C9D8B")) });
            var miniature = new Border { Margin = new Thickness(9), CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.Parse("#708EA99A")) }; Grid.SetColumn(miniature, 1); sample.Children.Add(miniature);
            var button = Action(modes[i], () => { appearance.SelectedIndex = index; HarborHost.SetPreference("appearance", index.ToString()); ApplyTheme(); return Task.CompletedTask; });
            var caption = Label(modes[i], 12); caption.TextAlignment = TextAlignment.Center;
            button.Tag = "appearance:" + index; button.Content = Spaced(8, sample, caption); button.Padding = new Thickness(8); button.Classes.Set("selected", index == appearance.SelectedIndex); button.Classes.Add("appearance");
            Grid.SetColumn(button, i); previews.Children.Add(button);
        }
        appearance.SelectionChanged += (_, _) => { foreach (var button in previews.Children.OfType<Button>()) button.Classes.Set("selected", Equals(button.Tag, "appearance:" + appearance.SelectedIndex)); };
        var palette = Row(new[] { "#29825B", "#5D8CBF", "#8973BC", "#C48F51", "#C47889", "#6D9997" }.Select(hex =>
        {
            var button = Action("", () => { color.Text = hex; HarborHost.SetPreference("themeHex", hex); ApplyTheme(); return Task.CompletedTask; });
            button.Width = button.Height = 28; button.MinHeight = 28; button.Padding = new Thickness(0); button.Background = new SolidColorBrush(Color.Parse(hex)); ToolTip.SetTip(button, hex); return (Control)button;
        }).ToArray());
        groups.Children.Add(Card(Spaced(18, Label("外观", 20), appearance, previews, Secondary("主题色"), palette, Between(color, Action("主题范围与反色", OpenThemeCustomizationAsync)), Action("应用外观", () =>
            {
                if (!Color.TryParse(color.Text, out _)) throw new IOException("请输入有效颜色，例如 #29825B。");
                HarborHost.SetPreference("appearance", appearance.SelectedIndex.ToString()); HarborHost.SetPreference("themeHex", color.Text!);
                HarborHost.SetPreference("glassClarity", ((int)clarity.Value).ToString()); ApplyTheme(); return Task.CompletedTask;
            }, true))));
        groups.Children.Add(Card(Spaced(18, Between(Label("背景与玻璃", 20), Action("壁纸库", OpenWallpapersAsync)), frost,
            Field("玻璃通透度 0–100", clarity), Field("壁纸不透明度", opacity), Field("壁纸柔化", wallpaperBlur), Field("磨砂柔化半径", backdropBlur), reduce, performance)));
        var welcomeName = Input("欢迎名称", HarborHost.GetPreference("username", "Player"));
        var voice = Choices(["Clara", "Adam", "Clara 2", "Morgan"], LauncherService.PreferenceNumber("welcomeVoice", 0));
        var volume = new Slider { Minimum = 0, Maximum = 100, Value = LauncherService.PreferenceNumber("voiceVolume", 65) };
        var sounds = Toggle("界面音效", "soundsEnabled", true); var voiceEnabled = Toggle("欢迎播报", "voiceEnabled", true);
        var introDuration = Input("3.8–7 秒", HarborHost.GetPreference("introDuration", "4.8"));
        groups.Children.Add(Card(VStack(Label("欢迎动画与声音", 24), Toggle("播放欢迎动画", "introEnabled", true), Field("显示名字", welcomeName),
            voiceEnabled, Field("欢迎声音", voice), Field("播报音量", volume), sounds, Field("动画时长", introDuration), Row(Action("保存欢迎设置", () =>
            {
                if (!double.TryParse(introDuration.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) || seconds is < 3.8 or > 7) throw new IOException("欢迎时长应为 3.8–7 秒。");
                HarborHost.SetPreference("username", welcomeName.Text ?? "Player"); HarborHost.SetPreference("welcomeVoice", voice.SelectedIndex.ToString());
                HarborHost.SetPreference("voiceVolume", ((int)volume.Value).ToString()); HarborHost.SetPreference("introDuration", introDuration.Text!); return Task.CompletedTask;
            }), Action("试听播报", () => PlayWelcomeVoiceAsync(voice.SelectedIndex, volume.Value / 100)), Action("预览欢迎动画", ShowWelcomeAsync)))));
        var gameRoot = Input("游戏库", HarborHost.GameRoot); var java = Input("游戏 Java", HarborHost.GetPreference("gameJava"));
        var memory = Input("最大内存 MB", HarborHost.GetPreference("memory", "3072")); var threads = Input("下载并发", HarborHost.GetPreference("downloadThreads", "8"));
        var source = Choices(["auto", "official", "mirror"]); source.SelectedItem = HarborHost.GetPreference("downloadSource", "auto");
        var client = Input("Microsoft OAuth Client ID（可选）", HarborHost.GetPreference("microsoftClientID"));
        groups.Children.Add(Card(VStack(Label("运行与下载", 24), Field("游戏库", gameRoot), Action("选择游戏库", async () => gameRoot.Text = await PickFolderAsync() ?? gameRoot.Text),
            Field("游戏 Java 路径", java), Field("最大内存 MB", memory), Toggle("前置补全", "completeDependencies"), Field("下载来源", source), Field("并发数 4–24", threads),
            Field("Microsoft 客户端 ID", client), Action("保存运行设置", () =>
            {
                if (!Path.IsPathFullyQualified(gameRoot.Text ?? "")) throw new IOException("请选择绝对路径的游戏库。");
                if (!int.TryParse(memory.Text, out var m) || m is < 512 or > 131072 || !int.TryParse(threads.Text, out var t) || t is < 4 or > 24) throw new IOException("内存或并发数无效。");
                HarborHost.SetPreference("gameRoot", gameRoot.Text!); HarborHost.SetPreference("gameJava", java.Text ?? ""); HarborHost.SetPreference("memory", memory.Text!);
                HarborHost.SetPreference("downloadThreads", threads.Text!); HarborHost.SetPreference("downloadSource", source.SelectedItem?.ToString() ?? "auto");
                HarborHost.SetPreference("microsoftClientID", client.Text ?? ""); _model.Refresh(); _model.Status = "运行设置已保存。"; return Task.CompletedTask;
            }, true))));
        var translator = Choices(["Bilibili", "Qwen", "MyMemory", "Google"]); translator.SelectedItem = HarborHost.GetPreference("translationProvider", "Bilibili");
        var key = Input("API Key（留空保留原密钥）", secret: true);
        var qwenEndpoint = Input("HTTPS 接口", HarborHost.GetPreference("qwenEndpoint", "https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions"));
        var qwenModel = Input("模型名称", HarborHost.GetPreference("qwenModel", "qwen-mt-plus"));
        groups.Children.Add(Card(VStack(Label("翻译与账号授权", 24), Secondary("社区译文与人工译文优先。在线补译只使用所选服务；本机补译在游戏运行时暂停。"),
            Field("在线翻译来源", translator), Field("Qwen 接口", qwenEndpoint), Field("Qwen 模型", qwenModel), Field("阿里云 Qwen-MT 密钥", key), Action("保存翻译设置", async () =>
            {
                _ = OnlineTranslationClient.QwenAddress(qwenEndpoint.Text);
                if (string.IsNullOrWhiteSpace(qwenModel.Text)) throw new IOException("请输入 Qwen 模型名称。");
                HarborHost.SetPreference("translationProvider", translator.SelectedItem?.ToString() ?? "Bilibili");
                HarborHost.SetPreference("qwenEndpoint", qwenEndpoint.Text ?? ""); HarborHost.SetPreference("qwenModel", qwenModel.Text.Trim());
                if (!string.IsNullOrWhiteSpace(key.Text)) await _model.Secrets.WriteAsync("translation:qwen", key.Text);
                key.Text = ""; _model.Status = "翻译设置已保存。";
            }), Action("删除翻译密钥", () => _model.Secrets.DeleteAsync("translation:qwen")),
            Toggle("本次运行缓存已授权凭据", "rememberCredentials", true), Toggle("仅本次会话登录（不读写系统钥匙环）", "sessionOnly"))));
        groups.Children.Add(Card(VStack(Label("维护", 24), Row(TaskAction("检查下载连接", async ct => { var result = await _model.Launcher.InvokeAsync("diagnostics", cancellation: ct); await DialogAsync("连接检测", Label(S(result, "report")), "关闭"); }),
            Action("打开应用数据", () => DesktopIntegration.OpenAsync(HarborHost.DataDirectory)), Action("导出设置", ExportSettingsAsync), Action("导入设置", ImportSettingsAsync)),
            Label("MC Harbor · Linux 1.7.1", 22), Secondary("作者 ADsurfboard · HMCL 3.16.4 · GPL-3.0-or-later"),
            Secondary("界面音效：JDSherbert · Ultimate UI SFX Pack"),
            Row(Action("音效作者", () => DesktopIntegration.OpenAsync("https://jdsherbert.itch.io/ultimate-ui-sfx-pack")), Action("项目与贡献者", () => DesktopIntegration.OpenAsync("https://github.com/ADsurfboard/MC-Harbor")), Action("反馈问题", () => DesktopIntegration.OpenAsync("https://github.com/ADsurfboard/MC-Harbor/issues"))))));
        var selectedCategory = 0; var categories = new[] { "外观", "欢迎动画", "运行", "维护" };
        var rail = new StackPanel { Width = 126, Spacing = 6 }; var categoryOfGroup = new[] { 0, 0, 1, 2, 2, 3 };
        var results = new StackPanel { Spacing = 10 }; var scroll = Scroll(groups);
        void ShowGroups()
        {
            for (var i = 0; i < groups.Children.Count; i++) groups.Children[i].IsVisible = categoryOfGroup[i] == selectedCategory;
            foreach (var button in rail.Children.OfType<Button>()) button.Classes.Set("selected", Equals(button.Tag, "settings:" + selectedCategory));
        }
        for (var i = 0; i < categories.Length; i++)
        {
            var category = i; var button = Action(categories[i], () => { selectedCategory = category; search.Text = ""; ShowGroups(); scroll.Offset = default; return Task.CompletedTask; });
            button.Classes.Add("category"); button.Tag = "settings:" + i; rail.Children.Add(button);
        }
        var resultScroll = Scroll(results); resultScroll.IsVisible = false;
        search.TextChanged += (_, _) =>
        {
            var searching = !string.IsNullOrWhiteSpace(search.Text); scroll.IsVisible = !searching; resultScroll.IsVisible = searching; results.Children.Clear();
            if (!searching) { ShowGroups(); return; }
            for (var i = 0; i < groups.Children.Count; i++)
            {
                var group = groups.Children[i]; if (!DescendantText(group).Contains(search.Text!, StringComparison.OrdinalIgnoreCase)) continue;
                var category = categoryOfGroup[i];
                var title = group.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault()?.Text ?? categories[category];
                var button = Action(title, () => { selectedCategory = category; search.Text = ""; ShowGroups(); group.BringIntoView(); return Task.CompletedTask; });
                button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch; button.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left;
                button.Content = Between(Spaced(5, Label(title, 14), Secondary(categories[category])), Label("›", 20)); results.Children.Add(button);
            }
            if (results.Children.Count == 0) results.Children.Add(EmptyState("没有找到设置", "试试外观、内存或翻译。", "搜索"));
        };
        search.Width = 280;
        var content = new Grid { ColumnDefinitions = new("126,*"), ColumnSpacing = 20 }; content.Children.Add(rail);
        var body = new Grid(); body.Children.Add(scroll); body.Children.Add(resultScroll); Grid.SetColumn(body, 1); content.Children.Add(body);
        var page = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 20, Margin = new Thickness(24) }; page.Children.Add(Between(Label("设置", 34), SearchField(search)));
        Grid.SetRow(content, 1); page.Children.Add(content); ShowGroups(); return page;
    }
    private static string DescendantText(Control control)
    {
        var own = control switch { TextBlock text => text.Text, ContentControl content => content.Content as string, _ => "" };
        return own + " " + string.Join(" ", control.GetLogicalChildren().OfType<Control>().Select(DescendantText));
    }
    private CheckBox Toggle(string label, string key, bool fallback = false)
    {
        var toggle = new CheckBox { Content = label, IsChecked = HarborHost.GetPreference(key, fallback ? "true" : "false") == "true" };
        toggle.IsCheckedChanged += (_, _) =>
        {
            HarborHost.SetPreference(key, toggle.IsChecked == true ? "true" : "false");
            if (key == "rememberCredentials" && _model.Secrets is SecretServiceStore secrets)
            {
                secrets.RememberThisSession = toggle.IsChecked == true;
                if (!secrets.RememberThisSession && secrets.CanPersist) secrets.ClearSessionCache();
            }
            if (key == "sessionOnly" && _model.Secrets is SecretServiceStore sessionSecrets) sessionSecrets.UseSessionOnly = toggle.IsChecked == true;
            ApplyTheme();
        };
        return toggle;
    }
    private void ApplyTheme()
    {
        var theme = new HarborTheme(); var light = theme.Light;
        if (_brandLight != light)
        {
            var mark = this.FindControl<Image>("BrandMark")!;
            var path = Path.Combine(HarborHost.ApplicationDirectory, "Assets", "Brand", light ? "Mark-dark.png" : "Mark.png");
            if (File.Exists(path)) { var previous = mark.Source as IDisposable; mark.Source = new Avalonia.Media.Imaging.Bitmap(path); previous?.Dispose(); _brandLight = light; }
        }
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;
            void Brush(string key, Color value) => app.Resources[key] = new SolidColorBrush(value);
            var surface = HarborTheme.Mix(theme.Reference, theme.Resolve("surfaces", theme.Reference), Math.Clamp(theme.Settings.SurfaceStrength, 0, 1));
            Brush("HarborForeground", theme.Resolve("primaryText", theme.Ink, true, surface));
            Brush("HarborHeading", theme.Resolve("accentText", theme.Ink, true, surface));
            Brush("HarborSecondary", theme.Resolve("secondaryText", Color.Parse(light ? "#58685E" : "#AABAB0"), true, surface));
            var fill = theme.Resolve("buttonFill", theme.Accent); Brush("HarborButtonFill", fill);
            Brush("HarborButtonInk", theme.Resolve("buttonText", HarborTheme.Readable(fill), true, fill));
            Brush("HarborIcons", theme.Resolve("icons", theme.Ink, true, surface));
            var controls = theme.Resolve("controls", theme.Accent);
            Brush("HarborSelection", Color.FromArgb(65, controls.R, controls.G, controls.B));
            Brush("HarborSelectionBorder", Color.FromArgb(140, controls.R, controls.G, controls.B));
            var border = theme.Resolve("borders", theme.Ink); Brush("HarborBorder", Color.FromArgb((byte)(Math.Clamp(theme.Settings.BorderStrength, 0, 1) * 255), border.R, border.G, border.B));
            Brush("HarborButtonSurface", Color.FromArgb(light ? (byte)95 : (byte)32, 255, 255, 255));
            Brush("HarborButtonHover", Color.FromArgb(light ? (byte)160 : (byte)53, 255, 255, 255));
            var alpha = HarborHost.GetPreference("frostedGlass") == "true" ? 28 : HarborHost.GetPreference("appearance") == "3" ? 26 : 8;
            Brush("HarborSurface", Color.FromArgb((byte)alpha, surface.R, surface.G, surface.B));
            foreach (var key in new[] { "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3", "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3" }) app.Resources[key] = controls;
            foreach (var key in new[] { "SystemControlHighlightAccentBrush", "SystemControlBackgroundAccentBrush", "AccentFillColorDefaultBrush", "SliderThumbBackground", "SliderTrackValueFill" }) Brush(key, controls);
        }
        this.FindControl<Border>("SidebarSurface")!.Background = Brushes.Transparent;
        _sidebarGlass.Background = new SolidColorBrush(light ? Color.Parse("#14EDF3F2") : Color.Parse("#101D2521"));
        UpdateGlassScene();
        UpdateVideoPause();
    }
    private async Task OpenThemeCustomizationAsync()
    {
        var settings = new HarborTheme().Settings;
        var panel = new StackPanel { Spacing = 12 }; var colors = new Dictionary<string, TextBox>(); var choices = new Dictionary<string, ComboBox>();
        foreach (var (area, title) in new[] { ("buttonFill", "主要按钮背景"), ("buttonText", "按钮文字与图标"), ("controls", "选中状态与控件"), ("icons", "界面图标"), ("accentText", "强调文字"), ("primaryText", "主要文字"), ("secondaryText", "辅助文字"), ("surfaces", "玻璃卡片底色"), ("borders", "卡片与按钮边框"), ("effects", "欢迎动画与流体配色") })
        {
            var input = Input("自定义 #RRGGBB", settings.Custom.GetValueOrDefault(area, "#29825B")); colors[area] = input;
            var choice = Choices(["跟随系统", "主题色", "反色", "自定义"], Array.IndexOf(new[] { "system", "theme", "inverse", "custom" }, settings.Roles.GetValueOrDefault(area, "system"))); choices[area] = choice;
            input.IsVisible = choice.SelectedIndex == 3; choice.SelectionChanged += (_, _) => input.IsVisible = choice.SelectedIndex == 3;
            panel.Children.Add(Field(title, VStack(choice, input)));
        }
        var inverse = Choices(["自动对比", "RGB 反色", "互补色", "自定义"], Array.IndexOf(new[] { "contrast", "rgb", "complementary", "custom" }, settings.InverseMode));
        var inverseHex = Input("反色", settings.InverseHex);
        var brightness = new Slider { Minimum = -1, Maximum = 1, Value = settings.InverseBrightness }; var saturation = new Slider { Minimum = 0, Maximum = 2, Value = settings.InverseSaturation };
        var protect = new CheckBox { Content = "保护文字对比度", IsChecked = settings.ProtectContrast };
        var surface = new Slider { Minimum = 0, Maximum = 1, Value = settings.SurfaceStrength }; var border = new Slider { Minimum = 0, Maximum = 1, Value = settings.BorderStrength };
        foreach (var control in new Control[] { Label("反色规则", 22), inverse, inverseHex, Field("反色亮度", brightness), Field("反色饱和度", saturation), protect, Field("底色强度", surface), Field("边框强度", border) }) panel.Children.Add(control);
        await DialogAsync("主题范围与反色", panel, "保存", () =>
        {
            foreach (var (area, input) in colors)
            {
                if (choices[area].SelectedIndex == 3 && !Color.TryParse(input.Text, out _)) throw new IOException("自定义颜色无效。");
                settings.Roles[area] = new[] { "system", "theme", "inverse", "custom" }[Math.Max(0, choices[area].SelectedIndex)]; settings.Custom[area] = input.Text ?? "";
            }
            if (!Color.TryParse(inverseHex.Text, out _)) throw new IOException("反色颜色无效。");
            settings.InverseMode = new[] { "contrast", "rgb", "complementary", "custom" }[Math.Max(0, inverse.SelectedIndex)]; settings.InverseHex = inverseHex.Text!;
            settings.InverseBrightness = brightness.Value; settings.InverseSaturation = saturation.Value; settings.ProtectContrast = protect.IsChecked == true;
            settings.SurfaceStrength = surface.Value; settings.BorderStrength = border.Value;
            HarborHost.SetPreference("themeCustomization", JsonSerializer.Serialize(settings, ThemeSettings.Json));
            ApplyTheme(); return Task.FromResult(true);
        });
    }
    private async Task ExportSettingsAsync()
    {
        var path = await SaveFileAsync("MC-Harbor-settings.json"); if (path is null) return;
        var source = Path.Combine(HarborHost.Paths.Config, "preferences.json");
        if (!File.Exists(source)) return;
        var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllBytesAsync(source)) ?? [];
        AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(settings.Where(item => IsExportableSetting(item.Key)).ToDictionary()));
    }
    private async Task ImportSettingsAsync()
    {
        var path = await PickFileAsync(".json"); if (path is null) return;
        var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllBytesAsync(path)) ?? throw new IOException("设置格式无效。");
        foreach (var (key, value) in settings.Where(item => IsExportableSetting(item.Key))) HarborHost.SetPreference(key, value);
        ApplyTheme(); UpdateWallpaper(); _model.Refresh(); await NavigateAsync("设置");
    }
    private static bool IsExportableSetting(string key) => !key.StartsWith("chat", StringComparison.Ordinal) && !key.StartsWith("friendNote:", StringComparison.Ordinal)
        && key is not "selectedAccount" and not "friendsEndpoint" && !key.Contains("token", StringComparison.OrdinalIgnoreCase) && !key.Contains("secret", StringComparison.OrdinalIgnoreCase);
}
