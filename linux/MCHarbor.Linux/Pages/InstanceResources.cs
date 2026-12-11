using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;
using MCHarbor.Linux.Platform;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private async Task<Control> ResourcesPageAsync(GameInstance game, string kind, CancellationToken cancellation, Action<string[]>? localize = null)
    {
        var query = Input(kind == "mods" ? "搜索中英文名称、作者、ID 或文件名" : "搜索资源");
        var filter = Choices(["全部", "已启用", "已停用"]); filter.Width = 105; filter.IsVisible = kind != "saves";
        var list = new ListBox();
        list.Classes.Add("resource-list");
        JsonObject[] entries = []; var selected = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var count = Secondary(""); var empty = EmptyState("没有匹配的资源", "导入文件或从下载中心安装。", "模组夹");
        var bulk = new WrapPanel(); var all = Action("全选", () => Task.CompletedTask); var description = Secondary(""); description.IsVisible = false;
        bool Enabled(JsonObject entry) => S(entry, "enabled") != "false";
        JsonObject[] Filtered() => entries.Where(entry => (filter.SelectedIndex == 0 || Enabled(entry) == (filter.SelectedIndex == 1))
            && (S(entry, "name") + " " + S(entry, "version") + " " + S(entry, "modId") + " " + S(entry, "authors") + " " + Path.GetFileName(S(entry, "path")))
                .Contains(kind == "mods" ? ResourceCatalog.KnownQuery(query.Text ?? "") : query.Text ?? "", StringComparison.OrdinalIgnoreCase)).OrderBy(entry => S(entry, "name"), StringComparer.CurrentCultureIgnoreCase).ToArray();
        JsonObject[] Selected()
        {
            var rows = entries.Where(entry => selected.Contains(S(entry, "path"))).ToArray();
            if (rows.Length == 0) throw new IOException("请先选择资源。");
            return rows;
        }
        void UpdateSelection()
        {
            count.Text = $"已选 {selected.Count} / {entries.Length}";
            bulk.IsEnabled = selected.Count > 0;
            var rows = Filtered(); all.Content = rows.Length > 0 && rows.All(row => selected.Contains(S(row, "path"))) ? "取消全选" : "全选";
            var first = entries.FirstOrDefault(row => selected.Contains(S(row, "path")));
            description.Text = first is null ? "" : S(first, "description"); description.IsVisible = kind == "mods" && !string.IsNullOrWhiteSpace(description.Text);
        }
        void Populate()
        {
            var rows = Filtered(); list.ItemsSource = rows; empty.IsVisible = rows.Length == 0; list.IsVisible = rows.Length > 0; UpdateSelection();
        }
        list.ItemTemplate = new FuncDataTemplate<JsonObject>((entry, _) =>
        {
            if (entry is null) return null;
            var path = S(entry, "path");
            var row = new Grid { ColumnDefinitions = new("54,*,Auto"), ColumnSpacing = 10 };
            Control icon = File.Exists(S(entry, "iconPath")) ? FileImage(S(entry, "iconPath"), 42, 42) : HarborIcon(kind == "mods" ? "设置" : "模组夹", 28);
            icon.Opacity = Enabled(entry) ? 1 : .45; row.Children.Add(icon);
            var name = Label(S(entry, "name").Replace(".disabled", ""), 14); name.MaxLines = 2;
            var detail = kind == "mods" ? string.Join(" · ", new[] { S(entry, "version"), S(entry, "modId"), S(entry, "authors") }.Where(value => value.Length > 0)) : Path.GetFileName(path);
            var text = Spaced(6, name, Secondary(detail + (Enabled(entry) ? "" : " · 已停用"))); Grid.SetColumn(text, 1); row.Children.Add(text);
            var links = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
            foreach (var (label, link) in (entry["links"] as JsonObject ?? []))
                if (Uri.TryCreate(link?.ToString(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                    links.Children.Add(Action(label, () => DesktopIntegration.OpenAsync(uri.AbsoluteUri)));
            Grid.SetColumn(links, 2); row.Children.Add(links);
            var checkbox = new CheckBox { Content = row, IsChecked = selected.Contains(path), Tag = "resource:" + Path.GetFileName(path), HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, Padding = new Avalonia.Thickness(10), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            checkbox.IsCheckedChanged += (_, _) => { if (checkbox.IsChecked == true) selected.Add(path); else selected.Remove(path); UpdateSelection(); };
            return checkbox;
        });
        async Task Reload(CancellationToken ct, bool resolve = false)
        {
            var args = LauncherService.Arguments(game); args["resolve"] = resolve;
            var resources = Rows(await _model.Launcher.InvokeAsync("resources", args, ct), "resources").Where(row => S(row, "kind") == kind).ToArray();
            if (kind == "mods")
            {
                entries = Rows(await _model.Launcher.InvokeAsync("mods", LauncherService.Arguments(game), ct), "mods");
                foreach (var entry in entries)
                {
                    var resource = resources.FirstOrDefault(row => S(row, "path") == S(entry, "path"));
                    entry["links"] = resource?["links"]?.DeepClone() ?? new JsonObject();
                }
            }
            else entries = resources;
            selected.IntersectWith(entries.Select(row => S(row, "path"))); Populate();
        }
        async Task Import(IEnumerable<string> files, CancellationToken ct)
        {
            var paths = files.Distinct().ToArray(); if (paths.Length == 0) return;
            await _model.Launcher.WriteInstanceAsync(game, async () =>
            {
                foreach (var path in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    if (kind == "saves") await _model.Launcher.InvokeAsync("installWorld", new Dictionary<string, object?> { ["file"] = path, ["runDirectory"] = game.RunDirectory, ["name"] = Path.GetFileNameWithoutExtension(path) }, ct);
                    else await InstanceFiles.ImportAsync(game, kind, path, ct);
                }
                return true;
            }, ct);
            await Reload(ct); _model.Status = $"已导入 {paths.Length} 个资源。";
        }
        async Task SetEnabled(bool enabled, CancellationToken ct)
        {
            var rows = Selected();
            await _model.Launcher.WriteInstanceAsync(game, () =>
            {
                foreach (var entry in rows.Where(row => Enabled(row) != enabled)) { ct.ThrowIfCancellationRequested(); InstanceFiles.Toggle(game, S(entry, "path")); }
                return Task.FromResult(true);
            }, ct);
            selected.Clear(); await Reload(ct); _model.Status = enabled ? "选中资源已启用。" : "选中资源已停用。";
        }
        all.Click += (_, _) =>
        {
            var rows = Filtered(); if (rows.All(row => selected.Contains(S(row, "path")))) foreach (var row in rows) selected.Remove(S(row, "path"));
            else foreach (var row in rows) selected.Add(S(row, "path")); Populate();
        };
        query.TextChanged += (_, _) => Populate(); filter.SelectionChanged += (_, _) => Populate();
        var import = TaskAction("导入", async ct =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = true,
                FileTypeFilter = [new("资源文件") { Patterns = kind == "mods" ? ["*.jar"] : ["*.zip"] }] });
            await Import(files.Select(file => file.TryGetLocalPath()).OfType<string>(), ct);
        });
        var toolbar = Spaced(12, Between(SearchField(query), filter, Action("下载", () => OpenCatalogAsync(kind switch { "mods" => "mod", "shaderpacks" => "shader", "saves" => "world", _ => "resourcepack" }, game), true), import),
            Row(Action("打开目录", async () => { var folder = Path.Combine(game.RunDirectory, kind); Directory.CreateDirectory(folder); await DesktopIntegration.OpenAsync(folder); }),
                TaskAction("识别资源来源", ct => Reload(ct, true))));
        if (kind != "saves") foreach (var button in new[] { TaskAction("启用", ct => SetEnabled(true, ct)), TaskAction("停用", ct => SetEnabled(false, ct)) }) bulk.Children.Add(button);
        if (kind == "mods")
        {
            bulk.Children.Add(Action("收藏到模组夹", () => SelectCollectionAsync(async folder =>
            {
                foreach (var item in Selected())
                {
                    var entry = await ModFolderStore.CollectAsync(S(item, "path"), S(item, "name"), game.Version, game.Loader, CancellationToken.None);
                    UpdateFolder(folder.Id, rows => rows.Where(row => row.Id != entry.Id).Append(entry).ToArray());
                }
            })));
            if (localize is not null) bulk.Children.Add(Action("语言汉化", () => { localize(Selected().Select(row => S(row, "path")).ToArray()); return Task.CompletedTask; }));
        }
        if (kind == "saves")
        {
            bulk.Children.Add(Action("编辑存档", () => EditWorldAsync(game, Path.GetFileName(S(Selected()[0], "path")))));
            bulk.Children.Add(TaskAction("备份存档", async ct =>
            {
                var args = LauncherService.Arguments(game); args["world"] = Path.GetFileName(S(Selected()[0], "path"));
                var backup = await _model.Launcher.InvokeAsync("backup", args, ct); _model.Status = "备份：" + S(backup, "path");
            }));
        }
        bulk.Children.Add(Action("移到回收站", async () =>
        {
            var rows = Selected();
            await DialogAsync("移除资源", Secondary($"将 {rows.Length} 个资源移到回收站。"), "移除", async () =>
            {
                await _model.Launcher.WriteInstanceAsync(game, async () =>
                {
                    foreach (var item in rows) await DesktopIntegration.TrashAsync(InstanceFiles.Child(Path.Combine(game.RunDirectory, kind), S(item, "path"), true), CancellationToken.None);
                    return true;
                });
                selected.Clear(); await Reload(CancellationToken.None); return true;
            });
        }));
        foreach (var button in bulk.Children) button.Margin = new Avalonia.Thickness(0, 0, 8, 8);
        var footer = Spaced(10, description, Between(Row(all, count), TaskAction("刷新资源", ct => Reload(ct))), bulk);
        var viewport = new Grid(); viewport.Children.Add(list); viewport.Children.Add(empty);
        var page = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14 };
        page.Children.Add(toolbar); Grid.SetRow(viewport, 1); page.Children.Add(viewport); Grid.SetRow(footer, 2); page.Children.Add(footer);
        Avalonia.Input.DragDrop.SetAllowDrop(page, true);
        page.AddHandler(Avalonia.Input.DragDrop.DropEvent, async (_, e) =>
        {
            var paths = e.DataTransfer.TryGetFiles()?.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray() ?? [];
            if (paths.Length > 0) { e.Handled = true; await Run("导入资源", ct => Import(paths, ct)); }
        });
        await Reload(cancellation); return page;
    }

    private async Task EditWorldAsync(GameInstance game, string world)
    {
        if (_model.Launcher.IsRunning(game)) throw new IOException("请先保存并退出游戏。");
        var args = new Dictionary<string, object?> { ["runDirectory"] = game.RunDirectory, ["world"] = world };
        var snapshot = await _model.Launcher.InvokeAsync("worldRead", args);
        var body = new StackPanel { Spacing = 12 }; var formHost = new ContentControl();
        var player = new ComboBox { ItemsSource = Rows(snapshot, "players"), ItemTemplate = new FuncDataTemplate<JsonObject>((item, _) => Label(S(item, "label"))) };
        player.SelectedItem = Rows(snapshot, "players").FirstOrDefault(item => S(item, "id") == S(snapshot, "player"));
        var readers = new Dictionary<string, Func<JsonNode?>>();
        void BuildForm()
        {
            readers.Clear(); var fields = new StackPanel { Spacing = 10 }; var values = snapshot["values"]!.AsObject();
            var names = new Dictionary<string, string> { ["name"] = "世界名称", ["gameMode"] = "游戏模式", ["difficulty"] = "难度", ["hardcore"] = "极限模式", ["cheats"] = "允许指令",
                ["day"] = "天数", ["dayTick"] = "日内时间", ["ageTicks"] = "世界累计时间", ["health"] = "生命值", ["hunger"] = "饱食度", ["saturation"] = "饱和度", ["xpLevel"] = "经验等级", ["xpProgress"] = "经验进度" };
            foreach (var (key, label) in names)
            {
                if (values[key] is null) continue;
                if (key is "hardcore" or "cheats")
                {
                    var toggle = new CheckBox { Content = label, IsChecked = values[key]!.ToString() == "1" }; fields.Children.Add(toggle);
                    readers[key] = () => JsonValue.Create(toggle.IsChecked == true ? 1 : 0);
                }
                else if (key is "gameMode" or "difficulty")
                {
                    var picker = Choices(key == "gameMode" ? ["生存", "创造", "冒险", "旁观"] : ["和平", "简单", "普通", "困难"], values[key]!.GetValue<int>());
                    fields.Children.Add(Field(label, picker)); readers[key] = () => JsonValue.Create(picker.SelectedIndex);
                }
                else
                {
                    var input = Input(label, values[key]!.ToString()); fields.Children.Add(Field(label, input));
                    readers[key] = () =>
                    {
                        if (key == "name") return JsonValue.Create(input.Text ?? "");
                        if (!double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number)) throw new IOException(label + "必须是有效数值。");
                        return JsonNode.Parse(input.Text!);
                    };
                }
            }
            formHost.Content = fields;
        }
        BuildForm();
        player.SelectionChanged += async (_, _) =>
        {
            if (player.SelectedItem is not JsonObject selected) return;
            await Run("读取玩家", async ct => { args["player"] = S(selected, "id"); snapshot = await _model.Launcher.InvokeAsync("worldRead", args, ct); BuildForm(); });
        };
        body.Children.Add(Field("玩家", player)); body.Children.Add(formHost);
        await DialogAsync("编辑存档 · " + world, body, "备份并保存", async () =>
        {
            args["player"] = S(snapshot, "player"); args["revision"] = S(snapshot, "revision");
            var changes = new JsonObject(); foreach (var (key, read) in readers) changes[key] = read(); args["changes"] = changes;
            var result = await _model.Launcher.WriteInstanceAsync(game, () => _model.Launcher.InvokeAsync("worldSave", args));
            _model.Status = "存档已保存，原件备份：" + S(result, "backup"); return true;
        });
    }

    private Control ScreenshotPage(GameInstance instance)
    {
        var root = Path.Combine(instance.RunDirectory, "screenshots");
        var grid = new MCHarbor.Linux.Controls.AdaptiveGrid { Minimum = 220, Maximum = 480, Gap = 14 }; var count = Secondary("");
        void Refresh()
        {
            grid.Children.Clear();
            var files = Directory.Exists(root) ? Directory.EnumerateFiles(root).Where(file => new[] { ".png", ".jpg", ".jpeg" }.Contains(Path.GetExtension(file).ToLowerInvariant()))
                .OrderByDescending(File.GetLastWriteTimeUtc).ToArray() : [];
            count.Text = $"{files.Length} 张截图";
            foreach (var path in files)
            {
                var image = FileImage(path, 320, 170); image.Width = double.NaN; image.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                var name = Secondary(Path.GetFileName(path)); name.MaxLines = 1; name.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
                var card = Card(Spaced(10, image, name, Between(Action("打开", () => DesktopIntegration.OpenAsync(path)), More(Action("移到回收站", async () =>
                {
                    if (!await DialogAsync("移除截图", Secondary("将 " + Path.GetFileName(path) + " 移到回收站。"), "移除")) return;
                    await DesktopIntegration.TrashAsync(InstanceFiles.Child(root, path, true), CancellationToken.None); Refresh();
                })))));
                card.Tag = "screenshot:" + Path.GetFileName(path); card.Padding = new Avalonia.Thickness(14); grid.Children.Add(card);
            }
            if (files.Length == 0) grid.Children.Add(EmptyState("暂无截图", "在游戏中按 F2 保存截图。", "游戏"));
        }
        var panel = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 16 };
        panel.Children.Add(Between(count, Action("打开截图目录", async () => { Directory.CreateDirectory(root); await DesktopIntegration.OpenAsync(root); }), Action("刷新截图", () => { Refresh(); return Task.CompletedTask; })));
        var scroll = Scroll(grid); Grid.SetRow(scroll, 1); panel.Children.Add(scroll); Refresh(); return panel;
    }

    private Control LogsPage(GameInstance instance)
    {
        var folder = Path.Combine(instance.RunDirectory, "logs"); string[] files = [];
        var picker = Choices([]); picker.MinWidth = 200;
        var content = Input("日志"); content.AcceptsReturn = true; content.IsReadOnly = true;
        content.TextWrapping = Avalonia.Media.TextWrapping.NoWrap; ScrollViewer.SetHorizontalScrollBarVisibility(content, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        content.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch; content.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        var summary = Secondary(""); var updating = false; var sequence = 0;
        async Task Load(CancellationToken ct)
        {
            var request = ++sequence;
            if (picker.SelectedIndex < 0 || picker.SelectedIndex >= files.Length) { content.Text = "暂无日志"; return; }
            var path = InstanceFiles.Child(folder, files[picker.SelectedIndex], true);
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.Asynchronous);
            var compressed = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
            if (!compressed) stream.Seek(Math.Max(0, stream.Length - 500_000), SeekOrigin.Begin);
            using var gzip = compressed ? new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Decompress, leaveOpen: true) : null;
            var buffer = new byte[compressed ? 4_000_001 : 500_001]; var length = 0; Stream input = gzip is null ? stream : gzip;
            while (length < buffer.Length)
            {
                var read = await input.ReadAsync(buffer.AsMemory(length), ct); if (read == 0) break; length += read;
            }
            if (request != sequence) return;
            content.Text = System.Text.Encoding.UTF8.GetString(buffer, 0, Math.Min(length, compressed ? 4_000_000 : 500_000));
            summary.Text = length == buffer.Length ? "日志较大，已限制显示范围。" : compressed ? "压缩日志" : "显示最新日志内容";
        }
        async Task Refresh(CancellationToken ct)
        {
            var old = picker.SelectedItem?.ToString();
            files = Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Where(file => new[] { ".log", ".txt" }.Contains(Path.GetExtension(file).ToLowerInvariant()) || file.EndsWith(".log.gz", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc).ToArray() : [];
            updating = true; picker.ItemsSource = files.Select(Path.GetFileName).ToArray(); picker.SelectedIndex = Math.Max(0, Array.FindIndex(files, file => Path.GetFileName(file) == old)); updating = false;
            await Load(ct);
        }
        picker.SelectionChanged += async (_, _) => { if (!updating) await Run("读取日志", Load); };
        var header = Between(picker, Action("复制日志", async () => { if (Clipboard is not null) await Clipboard.SetTextAsync(content.Text ?? ""); }), TaskAction("刷新日志", Refresh),
            More(Action("打开日志", () => picker.SelectedIndex < 0 || picker.SelectedIndex >= files.Length ? Task.CompletedTask : DesktopIntegration.OpenAsync(files[picker.SelectedIndex])),
                Action("打开日志目录", async () => { Directory.CreateDirectory(folder); await DesktopIntegration.OpenAsync(folder); })));
        var panel = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14 }; panel.Children.Add(header); Grid.SetRow(content, 1); panel.Children.Add(content); Grid.SetRow(summary, 2); panel.Children.Add(summary);
        panel.AttachedToVisualTree += async (_, _) => await Run("读取日志", Refresh); return panel;
    }
}
