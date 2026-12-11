using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;
using MCHarbor.Linux.Platform;
using MCHarbor.Linux.Controls;
using Avalonia.VisualTree;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private Control LibraryPage()
    {
        var search = Input("搜索游戏、版本或加载器");
        var list = new AdaptiveGrid();
        var featured = new ContentControl();
        void Populate()
        {
            list.Children.Clear();
            foreach (var game in _model.Games.Where(game => string.IsNullOrWhiteSpace(search.Text)
                || (GameName(game) + " " + game.Version + " " + game.Loader).Contains(search.Text, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(game => InstancePreferences.Get(game, "favorite") == "true"))
            {
                var grid = new Grid { ColumnDefinitions = new("60,*,18,Auto") };
                var image = FileImage(GameIcon(game), 46, 46);
                grid.Children.Add(image);
                var title = Label(GameName(game), 14); title.MaxLines = 1; title.TextTrimming = TextTrimming.CharacterEllipsis;
                var text = Spaced(6, title, Secondary(game.Version + " · " + game.Loader)); text.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(text, 1); grid.Children.Add(text);
                var more = Action("•••", () => ManageInstanceAsync(game)); more.Width = more.Height = 38; more.Padding = new Thickness(0);
                more.Content = HarborIcon("更多", 18); more.Tag = "instance-menu:" + game.Id;
                Avalonia.Automation.AutomationProperties.SetName(more, "管理 " + GameName(game));
                if (InstancePreferences.Get(game, "favorite") == "true") { var star = Secondary("★"); star.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(star, 2); grid.Children.Add(star); }
                Grid.SetColumn(more, 3); grid.Children.Add(more);
                var card = Card(grid); card.CornerRadius = new CornerRadius(19); card.Padding = new Thickness(16);
                card.Focusable = true; card.Tag = "game:" + game.Id;
                var menu = new ContextMenu();
                void Command(string title, Func<Task> command)
                {
                    var item = new MenuItem { Header = title }; item.Click += async (_, _) => await Run(title, async _ => await command()); menu.Items.Add(item);
                }
                Command("启动", () => Run("启动游戏", ct => LaunchGameAsync(game, null, ct)));
                Command("管理", () => ManageInstanceAsync(game));
                Command("更换图标", () => EditInstanceAppearanceAsync(game));
                Command("创建实例快捷方式", async () => { var folder = await PickFolderAsync(); if (folder is not null) _model.Status = DesktopIntegration.Shortcut(game, folder); });
                Command(InstancePreferences.Get(game, "favorite") == "true" ? "取消收藏" : "收藏", () => { InstancePreferences.Set(game, "favorite", InstancePreferences.Get(game, "favorite") == "true" ? "false" : "true"); Populate(); return Task.CompletedTask; });
                Command("打开目录", () => DesktopIntegration.OpenAsync(game.RunDirectory));
                Command("删除实例", () => DeleteInstanceAsync(game)); card.ContextMenu = menu;
                card.Classes.Set("instance-selected", _model.SelectedGame?.Directory == game.Directory);
                if (_model.SelectedGame?.Directory == game.Directory) card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("HarborSelectionBorder"));
                card.PointerPressed += (_, e) =>
                {
                    if (e.Source is Control source && (source is Button || source.GetVisualAncestors().OfType<Button>().Any())) return;
                    _model.SelectedGame = game; UpdateFeatured();
                    foreach (var sibling in list.Children.OfType<HarborGlassCard>())
                        sibling.Bind(Border.BorderBrushProperty, sibling.GetResourceObservable(ReferenceEquals(sibling, card) ? "HarborSelectionBorder" : "HarborBorder"));
                };
                card.KeyDown += (_, e) =>
                {
                    if (e.Key is not (Avalonia.Input.Key.Enter or Avalonia.Input.Key.Space)) return;
                    _model.SelectedGame = game; UpdateFeatured(); e.Handled = true;
                };
                list.Children.Add(card);
            }
            if (list.Children.Count == 0) list.Children.Add(EmptyState("暂无游戏", "安装 Minecraft，或导入已有整合包。"));
        }
        void UpdateFeatured()
        {
            if (_model.SelectedGame is not { } selected) { featured.Content = null; return; }
            var start = TaskAction(_model.Launcher.IsRunning(selected) ? "运行中" : "▶  启动游戏", ct => LaunchGameAsync(selected, null, ct), true); start.IsEnabled = !_model.Launcher.IsRunning(selected);
            var manage = Action("管理", () => ManageInstanceAsync(selected)); ToolTip.SetTip(manage, "管理实例");
            var actions = Row(start, manage);
            var name = Label(GameName(selected), 43); name.FontWeight = FontWeight.SemiBold; name.MaxLines = 2; name.TextTrimming = TextTrimming.CharacterEllipsis;
            var details = new Grid { RowDefinitions = new("Auto,Auto,Auto,*,Auto") };
            Control[] lines = [Secondary(selected.Loader), name, Secondary(selected.Version)];
            for (var i = 0; i < lines.Length; i++) { Grid.SetRow(lines[i], i); lines[i].Margin = new Thickness(0, 0, 0, 12); details.Children.Add(lines[i]); }
            Grid.SetRow(actions, 4); details.Children.Add(actions);
            var artwork = new Grid { Width = 230, Height = 213 };
            artwork.Children.Add(new WorldSculpture());
            var image = FileImage(GameIcon(selected), 94, 94); image.Margin = new Thickness(0, -14, 0, 0); artwork.Children.Add(image);
            var layout = new Grid { ColumnDefinitions = new("*,230"), Height = 213 }; layout.Children.Add(details); Grid.SetColumn(artwork, 1); layout.Children.Add(artwork);
            var hero = Card(layout); hero.Padding = new Thickness(30); hero.CornerRadius = new CornerRadius(28); featured.Content = hero;
        }
        search.TextChanged += (_, _) => Populate(); Populate(); UpdateFeatured();
        return PageScroll(Spaced(24, Between(Spaced(6, Label("游戏库", 34), Secondary($"{_model.Games.Count} 个游戏")), Action("导入整合包", ImportPackAsync), Action("＋ 安装", () => NavigateAsync("下载"), true)),
            featured, SearchField(search), list));
    }

    private async Task LaunchGameAsync(GameInstance instance, string? server, CancellationToken cancellation)
    {
        await PauseTranslationForGameAsync(); PlaySound("launch"); _wallpaperVideo?.Pause(true);
        try
        {
            var result = await _model.Launcher.LaunchAsync(instance, server, cancellation);
            _model.Status = "Minecraft 已退出，代码 " + S(result, "exitCode");
        }
        finally
        {
            _wallpaperVideo?.Pause(WindowState == WindowState.Minimized || HarborHost.GetPreference("performanceMode") == "true");
            foreach (var pending in _model.InstallQueue.Read()) await _model.InstallQueue.CommitAsync(pending.Id, CancellationToken.None);
            if (_pausedTranslation is { } paused && !_model.Launcher.AnyRunning)
            {
                _pausedTranslation = null; _ = Run("继续本机补译", ct => TranslateProjectAsync(paused.Project, paused.Selected, paused.Local, ct));
            }
        }
    }

    private async Task ImportPackAsync()
    {
        var file = await PickFileAsync(".zip", ".mrpack"); if (file is null) return;
        var name = Input("实例名称", Path.GetFileNameWithoutExtension(file));
        await DialogAsync("导入整合包", Field("名称", name), "导入", async () =>
        {
            var success = await _model.RunAsync("导入整合包", async ct =>
            {
                await _model.Launcher.InvokeAsync("import", new Dictionary<string, object?> { ["name"] = name.Text, ["file"] = file }, ct);
                _model.Refresh(); await NavigateAsync("游戏");
            });
            return success;
        });
    }

    private async Task ManageInstanceAsync(GameInstance instance)
    {
        _model.SelectedGame = instance;
        var content = new ContentControl { MinHeight = 280, MinWidth = 800, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        string[] labels = ["模组", "资源包", "光影", "存档", "汉化", "截图", "日志", "设置"];
        string[] kinds = ["mods", "resourcepacks", "shaderpacks", "saves", "localization", "screenshots", "logs", "settings"];
        var tabIndex = instance.Loader is "vanilla" or "Minecraft" ? 3 : 0;
        string[]? localizationPaths = null;
        Control? tabs = null;
        async void Select(int index)
        {
            tabIndex = index; var kind = kinds[index];
            await Run("读取" + labels[index], async ct =>
            {
                var page = kind switch
                {
                    "localization" => await LocalizationPageAsync(instance, ct, localizationPaths),
                    "screenshots" => ScreenshotPage(instance), "logs" => LogsPage(instance),
                    "settings" => InstanceSettings(instance), _ => await ResourcesPageAsync(instance, kind, ct, paths =>
                    {
                        localizationPaths = paths;
                        if (tabs is not null) SelectSegment(tabs, 4);
                    })
                };
                if (tabIndex == index) content.Content = kind is "mods" or "resourcepacks" or "shaderpacks" or "saves" or "logs" or "screenshots" or "localization" ? page : Scroll(page);
            });
        }
        tabs = Segments(labels, Select, tabIndex); Select(tabIndex);
        var actions = Row(
            Action("收藏／取消收藏", () =>
            {
                InstancePreferences.Set(instance, "favorite", InstancePreferences.Get(instance, "favorite") == "true" ? "false" : "true"); return Task.CompletedTask;
            }), Action("名称与图标", () => EditInstanceAppearanceAsync(instance)),
            Action("创建快捷方式", async () => { var folder = await PickFolderAsync(); if (folder is not null) _model.Status = DesktopIntegration.Shortcut(instance, folder); }),
            Action("备份", () => Run("备份存档", async ct => { var result = await _model.Launcher.InvokeAsync("backup", LauncherService.Arguments(instance), ct); _model.Status = "备份完成：" + S(result, "path"); })),
            Action("导出", () => ExportPackAsync(instance)), Action("移到回收站", () => DeleteInstanceAsync(instance)));
        actions.Children.Add(TaskAction("修复游戏文件", ct => _model.Launcher.WriteInstanceAsync(instance,
            () => _model.Launcher.InvokeAsync("repair", LauncherService.Arguments(instance), ct), ct)));
        actions.Children.Add(Action("依赖检查", () => InspectDependenciesAsync(instance)));
        actions.Children.Add(TaskAction("空间占用", async ct =>
        {
            var size = await InstanceFiles.MeasureAsync(instance.RunDirectory, ct);
            await DialogAsync("空间占用", VStack(Label($"{size.Bytes / 1024d / 1024d:F1} MB", 28), Secondary($"{size.Files} 个文件 · {instance.RunDirectory}")), "关闭");
        }));
        if (_model.Launcher.IsRunning(instance)) actions.Children.Add(Action("结束游戏…", async () =>
        {
            await DialogAsync("游戏仍在运行", Secondary("请优先在游戏内保存并退出。下面的结束请求可能丢失尚未保存的数据。"), "请求终止", () =>
            { _model.Launcher.RequestTermination(instance); return Task.FromResult(true); });
        }));
        var identity = new Grid { ColumnDefinitions = new("64,*") }; identity.Children.Add(FileImage(GameIcon(instance), 48, 48));
        var description = Spaced(5, Label(GameName(instance), 27), Secondary(instance.Version + " · " + instance.Loader)); Grid.SetColumn(description, 1); identity.Children.Add(description);
        var header = Between(identity,
            TaskAction("▶ 启动", ct => LaunchGameAsync(instance, null, ct), true), More(actions.Children.OfType<Button>().ToArray()));
        var workspace = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 18, Height = Math.Max(440, Bounds.Height - 230) };
        workspace.Children.Add(header); Grid.SetRow(tabs, 1); workspace.Children.Add(tabs); Grid.SetRow(content, 2); workspace.Children.Add(content);
        await DialogAsync("实例管理", workspace, "关闭", workspace: true);
        if (_section == "游戏" && !_closing) _page.Content = LibraryPage();
    }

    private async Task EditInstanceAppearanceAsync(GameInstance instance)
    {
        var name = Input("显示名称", GameName(instance));
        var icon = Input("图标路径", GameIcon(instance));
        await DialogAsync("实例外观", VStack(Field("名称", name), Field("图标", icon), Action("选择图标", async () => icon.Text = await PickFileAsync(".png", ".jpg") ?? icon.Text)), "保存", () =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) throw new IOException("请输入实例名称。");
            InstancePreferences.Set(instance, "name", name.Text.Trim());
            InstancePreferences.Set(instance, "icon", icon.Text ?? "");
            return Task.FromResult(true);
        });
    }

    private async Task InspectDependenciesAsync(GameInstance instance)
    {
        var result = await _model.Launcher.InvokeAsync("dependencyScan", LauncherService.Arguments(instance));
        var missing = Rows(result, "missing");
        var summary = VStack(Secondary($"已检查 {Rows(result, "mods").Length} 个模组 · 缺少 {missing.Length} 项必需依赖"));
        foreach (var row in missing) summary.Children.Add(Label(S(row, "owner") + " 需要 " + S(row, "id") + " · " + string.Join(" / ", (row["ranges"] as System.Text.Json.Nodes.JsonArray ?? []).Select(value => value?.ToString()))));
        await DialogAsync("依赖检查", summary, "补全必需依赖", async () =>
        {
            return await _model.RunAsync("补全依赖", ct => _model.Launcher.WriteInstanceAsync(instance,
                () => _model.Launcher.InvokeAsync("dependencyComplete", LauncherService.Arguments(instance), ct), ct));
        });
    }

    private async Task DeleteInstanceAsync(GameInstance instance)
    {
        await DialogAsync("删除实例", Secondary("将实例目录及其中的存档移到回收站。共享游戏目录会保留。"), "移到回收站", async () =>
        {
            await _model.Launcher.WriteInstanceAsync(instance, async () => { await DesktopIntegration.TrashAsync(InstanceFiles.ValidInstanceDirectory(instance), CancellationToken.None); return true; });
            _model.Refresh(); await NavigateAsync("游戏"); return true;
        });
    }

    private async Task ExportPackAsync(GameInstance instance)
    {
        var output = await SaveFileAsync(instance.Id + ".zip"); if (output is null) return;
        var args = LauncherService.Arguments(instance); args["output"] = output;
        await Run("导出整合包", async ct => { await _model.Launcher.InvokeAsync("export", args, ct); _model.Status = "已导出：" + output; });
    }

    private Control InstanceSettings(GameInstance instance)
    {
        var prefix = InstancePreferences.Prefix(instance);
        var inheritedMemory = InstancePreferences.Get(instance, "memory");
        var memory = Input("内存 MB", inheritedMemory.Length == 0 ? HarborHost.GetPreference("memory", "3072") : inheritedMemory);
        var inherit = new CheckBox { Content = "继承全局内存", IsChecked = inheritedMemory.Length == 0 };
        memory.IsEnabled = inherit.IsChecked != true; inherit.IsCheckedChanged += (_, _) => memory.IsEnabled = inherit.IsChecked != true;
        var name = Input("显示名称", GameName(instance));
        var java = Input("游戏 Java 路径", HarborHost.GetPreference(prefix + "java"));
        var arguments = Input("JVM 参数", HarborHost.GetPreference(prefix + "jvmArguments"));
        var width = Input("宽度", HarborHost.GetPreference(prefix + "width", "1280"));
        var height = Input("高度", HarborHost.GetPreference(prefix + "height", "800"));
        var full = new CheckBox { Content = "全屏", IsChecked = HarborHost.GetPreference(prefix + "fullscreen") == "true" };
        var size = Secondary("按需统计此实例目录中的文件。");
        var details = Card(Spaced(17, Label("实例", 20), Field("显示名称", name), Secondary(instance.RunDirectory),
            Row(Action("更换图标", () => EditInstanceAppearanceAsync(instance)), Action("恢复原图标", () => { InstancePreferences.Set(instance, "icon", ""); _model.Status = "已恢复实例原图标。"; return Task.CompletedTask; }),
                Action("打开实例目录", () => DesktopIntegration.OpenAsync(instance.RunDirectory)), Action("导出整合包", () => ExportPackAsync(instance)),
                Action("创建实例快捷方式", async () => { var directory = await PickFolderAsync(); if (directory is not null) _model.Status = DesktopIntegration.Shortcut(instance, directory); })),
            TaskAction("校验与修复", ct => _model.Launcher.WriteInstanceAsync(instance, () => _model.Launcher.InvokeAsync("repair", LauncherService.Arguments(instance), ct), ct))));
        var space = Card(Spaced(17, Label("空间", 20), size, TaskAction("计算空间占用", async ct => { var result = await InstanceFiles.MeasureAsync(instance.RunDirectory, ct); size.Text = $"{result.Bytes / 1024d / 1024d:F1} MB · {result.Files} 个文件"; })));
        var runtime = Card(Spaced(17, Label("运行", 20), inherit, Field("最大内存（MB）", memory), Field("游戏 Java", java), Action("选择 Java", async () => java.Text = await PickFileAsync() ?? java.Text),
            Field("额外 JVM 参数", arguments), Row(Field("宽度", width), Field("高度", height), full), Action("保存实例设置", () =>
            {
                if (inherit.IsChecked != true && (!int.TryParse(memory.Text, out var value) || value is < 512 or > 131072)) throw new IOException("内存范围为 512–131072 MB。");
                if (!int.TryParse(width.Text, out var w) || !int.TryParse(height.Text, out var h) || w < 640 || h < 480) throw new IOException("窗口尺寸至少为 640×480。");
                InstancePreferences.Set(instance, "name", name.Text?.Trim() ?? "");
                HarborHost.SetPreference(prefix + "memory", inherit.IsChecked == true ? "" : memory.Text!); HarborHost.SetPreference(prefix + "java", java.Text ?? "");
                HarborHost.SetPreference(prefix + "jvmArguments", arguments.Text ?? ""); HarborHost.SetPreference(prefix + "width", width.Text!);
                HarborHost.SetPreference(prefix + "height", height.Text!); HarborHost.SetPreference(prefix + "fullscreen", full.IsChecked == true ? "true" : "false");
                _model.Status = "实例设置已保存。"; return Task.CompletedTask;
            }, true)));
        return Spaced(20, details, space, runtime);
    }
}
