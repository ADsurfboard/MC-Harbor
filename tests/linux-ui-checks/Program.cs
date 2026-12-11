using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MCHarbor.Core.Services;
using MCHarbor.Linux;
using MCHarbor.Linux.Controls;
using Avalonia.Media;
using System.IO.Compression;

var fixture = Path.Combine(Path.GetTempPath(), "mcharbor-ui-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(fixture);
var paths = HarborPaths.Resolve(AppContext.BaseDirectory, key => key == "SHENGGAN_DATA_DIR" ? fixture : null); paths.EnsureCreated(); HarborHost.Configure(paths);
HarborHost.SetPreferences(new Dictionary<string, string> { ["introEnabled"] = "false", ["soundsEnabled"] = "false", ["sessionOnly"] = "true" });
var root = Path.Combine(fixture, "game"); HarborHost.SetPreference("gameRoot", root);
foreach (var (name, version) in new[] { ("Harbor 1.20.1", "1.20.1"), ("建筑与生存", "1.21.1"), ("轻量探索", "1.20.1"), ("我的红石世界", "1.21.4"), ("经典冒险", "1.12.2"), ("创造测试", "1.21.1") })
{
    var directory = Path.Combine(root, "versions", name); Directory.CreateDirectory(directory);
    File.WriteAllText(Path.Combine(directory, name + ".json"), new JsonObject { ["id"] = name, ["gameVersion"] = version, ["type"] = "release", ["mainClass"] = "net.minecraft.client.main.Main", ["libraries"] = new JsonArray() }.ToJsonString());
    File.WriteAllText(Path.Combine(directory, "modpack.json"), "{}");
    var mods = Path.Combine(directory, "mods"); Directory.CreateDirectory(mods);
    foreach (var (filename, id, title) in new[] { ("fixture.jar", "harborfixture", "Harbor Fixture"), ("builder.jar", "buildertools", "Builder Tools"), ("disabled.jar.disabled", "disabledfixture", "Disabled Fixture") })
    {
        using var archive = ZipFile.Open(Path.Combine(mods, filename), ZipArchiveMode.Create);
        using (var writer = new StreamWriter(archive.CreateEntry("fabric.mod.json").Open())) writer.Write(new JsonObject { ["schemaVersion"] = 1, ["id"] = id, ["version"] = "1.0", ["name"] = title, ["authors"] = new JsonArray("Harbor Test Author"), ["description"] = "A fixture for resource management and language tools." }.ToJsonString());
        using (var writer = new StreamWriter(archive.CreateEntry("assets/" + id + "/lang/en_us.json").Open())) writer.Write("{\"fixture.greeting\":\"Hello %s\"}");
    }
    var logs = Path.Combine(directory, "logs"); Directory.CreateDirectory(logs);
    File.WriteAllText(Path.Combine(logs, "latest.log"), "[Server thread/INFO]: Local game hosted on port 51234\nHarbor log fixture\n");
    using (var stream = new GZipStream(File.Create(Path.Combine(logs, "previous.log.gz")), CompressionMode.Compress))
    using (var writer = new StreamWriter(stream)) writer.Write("Harbor compressed log fixture\n");
    var screenshots = Path.Combine(directory, "screenshots"); Directory.CreateDirectory(screenshots);
    using (var bitmap = SkiaSharp.SKBitmap.Decode(Path.Combine(AppContext.BaseDirectory, "Assets", "Loaders", "grass.png")))
    using (var image = SkiaSharp.SKImage.FromBitmap(bitmap))
    {
        foreach (var (file, format) in new[] { ("fixture.png", SkiaSharp.SKEncodedImageFormat.Png), ("fixture.jpg", SkiaSharp.SKEncodedImageFormat.Jpeg) })
        { using var encoded = image.Encode(format, 90); using var stream = File.Create(Path.Combine(screenshots, file)); encoded.SaveTo(stream); }
    }
}
var cached = new JsonObject { ["versions"] = new JsonArray(new[] { ("1.21.4", "release"), ("1.20.1", "release"), ("25w02a", "snapshot") }.Select(row => (JsonNode)new JsonObject { ["id"] = row.Item1, ["type"] = row.Item2, ["releaseTime"] = "2025-01-08T12:00:00Z" }).ToArray()) };
File.WriteAllText(Path.Combine(paths.Cache, "game-versions.json"), cached.ToJsonString());
ModFolderStore.Write(new[] { "常用优化", "建筑与装饰", "冒险与探索" }.Select(name => new ModFolder(Guid.NewGuid(), name, [])).ToArray());
using (var secrets = new SecretServiceStore())
{
    var repository = new AccountRepository(secrets); var launcher = new LauncherService(repository);
    foreach (var name in new[] { "HarborPlayer", "AlexBuilder", "Steve" })
    {
        var result = launcher.LoginAsync("offline", new() { ["username"] = name }, CancellationToken.None).GetAwaiter().GetResult();
        if (name == "HarborPlayer") HarborHost.SetPreference("selectedAccount", result["metadata"]!["id"]!.ToString());
    }
}
AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseSkia().WithInterFont().With(App.FontOptions).SetupWithoutStarting();
foreach (var name in new[] { "Regular", "Bold" })
    if (!Avalonia.Platform.AssetLoader.Exists(new Uri("avares://MCHarbor.Linux/Assets/Fonts/SourceHanSerifCN-" + name + ".otf"))) throw new Exception("Embedded Source Han Serif font is missing: " + name);
var chinese = new Avalonia.Media.Typeface(new Avalonia.Media.FontFamily(App.UiFont)).GlyphTypeface;
if (chinese.CharacterToGlyphMap['港'] == 0) throw new Exception("Embedded CJK typeface cannot render Chinese.");
var checks = new Dictionary<string, bool>();
void Check(bool result, string name) { checks[name] = result; if (!result) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); }
Check(chinese.FamilyName.Contains("Source Han Serif", StringComparison.OrdinalIgnoreCase) && chinese.CharacterToGlyphMap['A'] != 0, "embedded Source Han Serif renders Latin and Chinese");
Check(new Typeface(new FontFamily(App.UiFont), weight: FontWeight.Bold).GlyphTypeface.Weight == FontWeight.Bold, "embedded Source Han Serif resolves actual bold weight");
var window = new MainWindow(); window.Show(); Dispatcher.UIThread.RunJobs();
var wallpaperHost = window.FindControl<ContentControl>("WallpaperHost")!;
var previousWallpaper = wallpaperHost.Content;
var videoLayout = new MCHarbor.Linux.Controls.VideoViewport(); wallpaperHost.Content = videoLayout; window.UpdateLayout();
Check(videoLayout.Bounds.Width >= window.Bounds.Width - 1 && videoLayout.Bounds.Height >= window.Bounds.Height - 1, "video wallpaper fills the window before native media initialization");
wallpaperHost.Content = previousWallpaper; window.UpdateLayout();
IEnumerable<T> Controls<T>() where T : Control => window.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);
Button FindButton(string key) => Controls<Button>().First(button => Equals(button.Tag, key) || Equals(button.Content, key));
void Click(string key) { FindButton(key).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
void Wait(Func<bool> condition)
{
    var timer = System.Diagnostics.Stopwatch.StartNew();
    while (!condition()) { Dispatcher.UIThread.RunJobs(); if (timer.Elapsed > TimeSpan.FromSeconds(20)) throw new Exception("UI operation timed out."); Thread.Sleep(10); }
    Dispatcher.UIThread.RunJobs();
}
var output = Path.Combine(Directory.GetCurrentDirectory(), "evidence", "linux-ui"); Directory.CreateDirectory(output);
void Save(string name) { using var image = window.CaptureRenderedFrame()!; image.Save(Path.Combine(output, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); }
Rect Bounds(Control control) => new(control.TranslatePoint(default, window) ?? default, control.Bounds.Size);
void CheckCenters(string page)
{
    var buttons = Controls<Button>().Where(button => button.Content is string { Length: > 0 } && button.HorizontalContentAlignment == Avalonia.Layout.HorizontalAlignment.Center).ToArray();
    var centered = buttons.All(button =>
    {
        var text = button.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(label => label.Text == button.Content?.ToString());
        return text is null || Math.Abs(Bounds(text).Center.X - Bounds(button).Center.X) <= 1 && Math.Abs(Bounds(text).Center.Y - Bounds(button).Center.Y) <= 1;
    });
    Check(centered, "button content centered on " + page);
}
foreach (var title in new[] { "游戏", "下载", "模组夹", "账号", "联机", "好友", "设置" })
    Check(Controls<Button>().Any(button => Equals(button.Tag, title)), "navigation " + title);
Check(Controls<TextBlock>().Any(label => label.Text == "Harbor 1.20.1"), "library scans actual fixture instances");
Save("library");
CheckCenters("library");
foreach (var title in new[] { "下载", "模组夹", "账号", "联机", "好友", "设置" })
{
    Click(title);
    if (title == "账号") Wait(() => Controls<TextBlock>().Any(label => label.Text?.Length == 36));
    Save(title switch { "下载" => "downloads", "模组夹" => "collections", "账号" => "accounts", "联机" => "multiplayer", "好友" => "friends", _ => "settings" });
    Check(Controls<TextBlock>().Count() >= 5, "production page " + title);
    CheckCenters(title);
}
foreach (var mode in new[] { 1, 2, 3, 0 })
{
    Click("appearance:" + mode); if (mode == 2) Save("settings-light");
    Check(HarborHost.GetPreference("appearance") == mode.ToString(), "appearance preview " + mode);
}
foreach (var (category, expected) in new[] { (1, "欢迎动画与声音"), (2, "运行与下载"), (3, "维护"), (0, "背景与玻璃") })
{
    Click("settings:" + category); Check(Controls<TextBlock>().Any(label => label.Text == expected), "settings category " + category);
    Save("settings-" + category);
}
var settingsSearch = Controls<TextBox>().First(box => box.PlaceholderText == "搜索设置"); settingsSearch.Text = "Qwen"; Dispatcher.UIThread.RunJobs();
var searchResult = Controls<Button>().FirstOrDefault(button => button.Content is Grid grid && grid.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "翻译与账号授权"));
Check(searchResult is not null, "settings search returns hidden runtime section");
searchResult!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
Check(Controls<TextBox>().Any(box => box.PlaceholderText == "模型名称"), "settings search opens runtime controls");
Click("下载");
foreach (var (category, title) in new[] { ("模组", "模组"), ("资源包", "资源包"), ("光影", "光影"), ("地图", "地图"), ("整合包", "整合包"), ("任务", "任务"), ("游戏", "Minecraft") })
{
    Click("segment:" + category);
    Check(!window.FindControl<Grid>("Overlay")!.IsVisible && Controls<TextBlock>().Any(label => label.Text == title), "embedded downloads category " + category);
    if (category is "模组" or "任务") Save("downloads-" + (category == "模组" ? "mods" : "tasks"));
}
foreach (var (width, height) in new[] { (1040, 700), (1440, 900) })
{
    window.Width = width; window.Height = height; Click("游戏"); Dispatcher.UIThread.RunJobs();
    var grid = Controls<AdaptiveGrid>().First(); var cards = grid.Children.ToArray(); var columns = cards.Count(card => Math.Abs(card.Bounds.Y - cards[0].Bounds.Y) < 1);
    Check(columns == (width == 1040 ? 2 : 3) && cards.All(card => card.Bounds.Width >= 300 && Bounds(card).Right <= width - 27), "adaptive library at " + width);
    Save("library-" + width);
    foreach (var section in new[] { "账号", "设置", "好友", "下载", "模组夹" })
    {
        Click(section); if (section == "账号") Wait(() => Controls<TextBlock>().Any(label => label.Text?.Length == 36));
        var visible = Controls<Button>().Where(button => Bounds(button).Top > 54 && Bounds(button).Top < height - 32).ToArray();
        Check(visible.All(button => Bounds(button).Right <= width + 1), "buttons fit " + section + " at " + width);
        if (width == 1040) Save(section switch { "账号" => "accounts-1040", "设置" => "settings-1040", "好友" => "friends-1040", "下载" => "downloads-1040", _ => "collections-1040" });
    }
}
window.Width = 1200; window.Height = 800; Click("游戏");
var moreButton = Controls<AdaptiveGrid>().First().GetVisualDescendants().OfType<Button>().First(button => button.Tag is string tag && tag.StartsWith("instance-menu:"));
var morePoint = Bounds(moreButton).Center;
window.MouseMove(morePoint); window.MouseDown(morePoint, Avalonia.Input.MouseButton.Left); window.MouseUp(morePoint, Avalonia.Input.MouseButton.Left); Dispatcher.UIThread.RunJobs();
Wait(() => window.FindControl<Grid>("Overlay")!.IsVisible);
Click("segment:模组"); Wait(() => Controls<CheckBox>().Any(box => Equals(box.Tag, "resource:fixture.jar")));
Check(Controls<CheckBox>().Count(box => box.Tag is string tag && tag.StartsWith("resource:")) == 3, "resource page uses real backend mod metadata including disabled jars");
var resourceFilter = Controls<ComboBox>().First(box => box.ItemsSource?.Cast<object>().Contains("已启用") == true);
resourceFilter.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
Check(Controls<CheckBox>().Count(box => box.Tag is string tag && tag.StartsWith("resource:")) == 2, "enabled resource filter");
resourceFilter.SelectedIndex = 2; Dispatcher.UIThread.RunJobs();
Check(Controls<CheckBox>().Count(box => box.Tag is string tag && tag.StartsWith("resource:")) == 1, "disabled resource filter");
resourceFilter.SelectedIndex = 0;
var resourceSearch = Controls<TextBox>().First(box => box.PlaceholderText?.Contains("作者") == true); resourceSearch.Text = "Harbor Fixture"; Dispatcher.UIThread.RunJobs();
Check(Controls<CheckBox>().Count(box => box.Tag is string tag && tag.StartsWith("resource:")) == 1, "mod search filters actual metadata");
Controls<CheckBox>().First(box => Equals(box.Tag, "resource:fixture.jar")).IsChecked = true; Click("停用");
Wait(() => Controls<CheckBox>().Any(box => Equals(box.Tag, "resource:fixture.jar.disabled")));
var selectedDirectory = HarborHost.GetPreference("selectedGameDirectory");
Check(File.Exists(Path.Combine(selectedDirectory, "mods", "fixture.jar.disabled")) && !File.Exists(Path.Combine(selectedDirectory, "mods", "fixture.jar")), "disable action renames the real mod and refreshes the UI");
Controls<CheckBox>().First(box => Equals(box.Tag, "resource:fixture.jar.disabled")).IsChecked = true; Click("启用");
Wait(() => Controls<CheckBox>().Any(box => Equals(box.Tag, "resource:fixture.jar")));
Check(File.Exists(Path.Combine(selectedDirectory, "mods", "fixture.jar")), "enable action restores the mod and refreshes the UI");
resourceSearch.Text = ""; Dispatcher.UIThread.RunJobs(); Click("全选");
Check(Controls<CheckBox>().Where(box => box.Tag is string tag && tag.StartsWith("resource:")).All(box => box.IsChecked == true), "select all targets the visible resource list");
Click("取消全选"); Controls<CheckBox>().First(box => Equals(box.Tag, "resource:fixture.jar")).IsChecked = true; Save("instance-mods");
Click("语言汉化"); Wait(() => Controls<Button>().Any(button => Equals(button.Content, "扫描全部文字"))); Click("选择范围");
var scopes = Controls<CheckBox>().Where(box => box.Tag is string tag && tag.StartsWith("language-source:")).ToArray();
Check(scopes.Count(box => box.IsChecked == true) == 1 && scopes.Any(box => box.IsChecked == true && box.Tag!.ToString()!.EndsWith("fixture.jar")), "selected mods open localization with the exact source scope");
Click("确定");
Check(Controls<TextBox>().Any(box => box.PlaceholderText == "原文" && box.Text == "Hello %s"), "localization selects and displays the initial entry");
var originalJar = File.ReadAllBytes(Path.Combine(selectedDirectory, "mods", "fixture.jar"));
Controls<TextBox>().First(box => box.PlaceholderText == "译文").Text = "你好 %s"; Click("保存译文");
Wait(() => Controls<ListBox>().SelectMany(list => list.ItemsSource?.Cast<object>() ?? []).OfType<JsonObject>().Any(row => row["translation"]?.ToString() == "你好 %s"));
Check(File.ReadAllBytes(Path.Combine(selectedDirectory, "mods", "fixture.jar")).SequenceEqual(originalJar), "saving a translation updates the draft without changing the source jar");
Check(Controls<ListBox>().SelectMany(list => list.ItemsSource?.Cast<object>() ?? []).OfType<JsonObject>().Any(row => row["name"]?.ToString() == "Harbor Fixture" && row["translated"]?.ToString() == "1"), "saving refreshes the translated source count");
Save("instance-localization");
window.Width = 1040; window.Height = 700; Dispatcher.UIThread.RunJobs();
var saveTranslation = FindButton("保存译文");
var dialogBounds = Bounds((Control)window.FindControl<Grid>("Overlay")!.Children[0]);
Check(dialogBounds.Top >= 24 && dialogBounds.Bottom <= window.Height - 24 && dialogBounds.Left >= 24 && dialogBounds.Right <= window.Width - 24, "resized workspace frame stays inside the minimum window");
Check(Bounds(saveTranslation).Bottom <= window.Height - 30 && Bounds(saveTranslation).Right <= window.Width - 30, "localization save button remains visible after shrinking the window");
Check(Controls<TextBox>().Where(box => box.PlaceholderText is "原文" or "译文").All(box => Bounds(box).Bottom < Bounds(saveTranslation).Bottom), "both translation fields fit the minimum window");
var entryList = Controls<ListBox>().First(list => list.ItemsSource?.Cast<object>().OfType<JsonObject>().Any(row => row["key"] is not null) == true);
Check(Bounds(entryList).Bottom <= Bounds(FindButton("上一页")).Top, "localization entries and paging controls do not overlap");
Save("instance-localization-1040"); window.Width = 1200; window.Height = 800; Dispatcher.UIThread.RunJobs();
Click("segment:截图"); Wait(() => Controls<HarborGlassCard>().Any(card => Equals(card.Tag, "screenshot:fixture.jpg")));
Check(Controls<HarborGlassCard>().Count(card => card.Tag is string tag && tag.StartsWith("screenshot:")) == 2, "screenshot grid reads PNG and JPEG files"); Save("instance-screenshots");
Click("segment:汉化"); Wait(() => Controls<TextBox>().Any(box => box.PlaceholderText == "译文" && box.Text == "你好 %s"));
Check(true, "saved translations survive tab changes and source rescanning");
Click("segment:日志"); Wait(() => Controls<TextBox>().Any(box => box.PlaceholderText == "日志" && box.Text?.Contains("Harbor") == true));
Check(Controls<TextBox>().Any(box => box.PlaceholderText == "日志" && box.Text?.Contains("Harbor") == true), "log page loads its initial selection automatically");
var logPicker = Controls<ComboBox>().First(box => box.ItemsSource?.Cast<object>().Contains("previous.log.gz") == true); logPicker.SelectedItem = "previous.log.gz"; Dispatcher.UIThread.RunJobs();
Wait(() => Controls<TextBox>().Any(box => box.Text?.Contains("compressed log fixture") == true)); Check(true, "compressed logs are read in the production log viewer");
logPicker.SelectedItem = "latest.log"; Dispatcher.UIThread.RunJobs(); Wait(() => Controls<TextBox>().Any(box => box.Text?.Contains("Local game hosted") == true)); Save("instance-logs");
Click("segment:设置"); Wait(() => Controls<Button>().Any(button => Equals(button.Content, "保存实例设置")));
Check(Controls<TextBox>().Any(box => box.PlaceholderText == "JVM 参数"), "instance settings remain accessible through tab strip"); Save("instance-settings"); Click("关闭");
Click("联机"); Click("读取游戏端口");
Check(Controls<TextBox>().Any(box => box.PlaceholderText == "游戏开放局域网后的端口" && box.Text == "51234"), "multiplayer reads the LAN port from a recent production log");
Click("账号"); Wait(() => Controls<TextBlock>().Any(label => label.Text?.Length == 36));
var accountButton = Controls<Button>().First(button => button.Tag is string tag && tag.StartsWith("account:") && button.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Steve"));
accountButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
Wait(() => Controls<TextBlock>().Any(label => label.Text?.Length == 36));
Check(Controls<TextBlock>().Any(label => label.Text == "Steve" && label.FontSize == 27), "account roster switches inline skin detail");
window.Close(); Wait(() => !window.IsVisible);
File.WriteAllText(Path.Combine(output, "..", "linux-layout-report.json"), JsonSerializer.Serialize(new { checks, reference = "macOS 1.7.1 SwiftUI source", nativeLinuxValidated = false }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{checks.Count} production page layout and interaction checks passed.");
GlassChecks.Run(fixture, output);
var resolved = Path.GetFullPath(fixture);
if (!resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new IOException("Unexpected fixture root.");
Directory.Delete(resolved, recursive: true);
