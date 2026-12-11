using Avalonia.Controls;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;
using System.Text.Json.Nodes;
using MCHarbor.Linux.Platform;
using Avalonia;
using Avalonia.Layout;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private Control DownloadsPage()
    {
        var body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        string[] titles = ["游戏", "模组", "资源包", "光影", "地图", "整合包", "任务"];
        string[] kinds = ["minecraft", "mod", "resourcepack", "shader", "world", "modpack", "tasks"];
        void Select(int index) { _downloadCategory = index; body.Content = index == 0 ? MinecraftVersionsPage() : index == 6 ? DownloadTasksPage() : CatalogPage(kinds[index], _model.SelectedGame); }
        var navigation = Segments(titles, Select, _downloadCategory); navigation.Margin = new Thickness(24, 9, 24, 9);
        var page = new Grid { RowDefinitions = new("Auto,*") }; page.Children.Add(navigation); Grid.SetRow(body, 1); page.Children.Add(body); Select(_downloadCategory); return page;
    }
    private int _downloadCategory;
    private Control MinecraftVersionsPage()
    {
        var filter = Choices(["正式版", "快照", "全部"]); var query = Input("搜索 Minecraft 版本");
        var list = new ListBox { MinHeight = 150,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<JsonObject>((version, _) =>
            {
                var row = Between(Spaced(5, Label(S(version, "id"), 18), Secondary(S(version, "releaseTime").Split('T')[0])), Action("安装", () => InstallVersionAsync(S(version, "id")), true));
                return new Border { Child = row, Padding = new Thickness(17), BorderThickness = new Thickness(0, 0, 0, .5), BorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#18AABAB0")) };
            }) }; list.Classes.Add("versions"); JsonObject[] versions = [];
        void Populate()
        {
            list.ItemsSource = versions.Where(row => (filter.SelectedIndex == 2 || S(row, "type") == (filter.SelectedIndex == 0 ? "release" : "snapshot"))
                && S(row, "id").Contains(query.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        async Task Load(CancellationToken ct)
        {
            var cache = Path.Combine(HarborHost.Paths.Cache, "game-versions.json");
            JsonObject data;
            try { data = await _model.Launcher.InvokeAsync("gameVersions", cancellation: ct); AtomicFile.Write(cache, System.Text.Encoding.UTF8.GetBytes(data.ToJsonString())); }
            catch (IOException) when (File.Exists(cache)) { data = JsonNode.Parse(await File.ReadAllTextAsync(cache, ct))!.AsObject(); _model.Status = "正在显示离线版本缓存。"; }
            versions = Rows(data, "versions"); Populate();
        }
        filter.SelectionChanged += (_, _) => Populate(); query.TextChanged += (_, _) => Populate();
        var cached = Path.Combine(HarborHost.Paths.Cache, "game-versions.json");
        if (File.Exists(cached)) { try { versions = Rows(JsonNode.Parse(File.ReadAllText(cached))!.AsObject(), "versions"); Populate(); } catch (System.Text.Json.JsonException) { } }
        query.Width = 200;
        var card = Card(list); card.Padding = new Thickness(0); card.CornerRadius = new CornerRadius(23);
        var panel = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 22, Margin = new Thickness(28, 14, 28, 28) };
        panel.Children.Add(Between(Label("Minecraft", 34), TaskAction("刷新游戏版本", Load)));
        var filters = Between(Segments(["正式版", "快照", "全部"], index => filter.SelectedIndex = index), SearchField(query));
        Grid.SetRow(filters, 1); panel.Children.Add(filters); Grid.SetRow(card, 2); panel.Children.Add(card);
        panel.AttachedToVisualTree += async (_, _) => { if (versions.Length == 0) await Run("读取 Minecraft 版本", Load); };
        return panel;
    }
    private Control DownloadTasksPage()
    {
        var work = new StackPanel { Spacing = 8 };
        void Populate()
        {
        work.Children.Clear();
        foreach (var pending in _model.InstallQueue.Read()) work.Children.Add(Card(VStack(Label(pending.Title), Secondary("待安装 · " + GameName(pending.Instance)),
            Row(TaskAction("安装", async ct => { if (!await _model.InstallQueue.CommitAsync(pending.Id, ct)) _model.Status = "游戏仍在运行，将在退出后安装。"; }),
                TaskAction("取消安装", ct => _model.InstallQueue.CancelAsync(pending.Id, ct))))));
        foreach (var item in _model.Work) work.Children.Add(Card(VStack(Label(item.Title), Secondary(item.Detail), item.Active ? Action("取消", () => { item.Cancellation.Cancel(); return Task.CompletedTask; }) : Secondary(""))));
        if (work.Children.Count == 0) work.Children.Add(EmptyState("没有下载任务", "下载和待安装的资源会显示在这里。", "下载"));
        }
        System.ComponentModel.PropertyChangedEventHandler changed = (_, _) => Populate();
        work.AttachedToVisualTree += (_, _) => { _model.PropertyChanged += changed; Populate(); }; work.DetachedFromVisualTree += (_, _) => _model.PropertyChanged -= changed;
        return PageScroll(Spaced(18, Label("任务", 34), work));
    }

    private async Task InstallVersionAsync(string version)
    {
        var name = Input("实例名称", version); var loader = Choices(["vanilla", "fabric", "forge", "neoforge", "quilt", "optifine", "legacyfabric", "cleanroom"]);
        var loaderVersion = Choices([]);
        loader.SelectionChanged += async (_, _) =>
        {
            if (loader.SelectedIndex <= 0) { loaderVersion.ItemsSource = Array.Empty<string>(); return; }
            await Run("读取加载器", async ct =>
            {
                var result = await _model.Launcher.InvokeAsync("loaders", new Dictionary<string, object?> { ["version"] = version, ["loader"] = loader.SelectedItem?.ToString() }, ct);
                loaderVersion.ItemsSource = (result["versions"] as JsonArray ?? []).Select(item => item?.ToString()).ToArray(); loaderVersion.SelectedIndex = 0;
            });
        };
        await DialogAsync("安装 Minecraft " + version, VStack(Field("实例名称", name), Field("加载器", loader), Field("加载器版本", loaderVersion)), "安装", async () =>
        {
            if (string.IsNullOrWhiteSpace(name.Text) || name.Text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Text.Any(char.IsControl)) throw new IOException("实例名称无效。");
            if (loader.SelectedIndex > 0 && loaderVersion.SelectedItem is null) throw new IOException("请选择有效的加载器版本。");
            var success = await _model.RunAsync("安装 " + version, async ct =>
            {
                await _model.Launcher.InvokeAsync("install", new Dictionary<string, object?> { ["name"] = name.Text, ["version"] = version,
                    ["loader"] = loader.SelectedItem?.ToString(), ["loaderVersion"] = loaderVersion.SelectedItem?.ToString() ?? "" }, ct);
                _model.Refresh();
            });
            return success;
        });
    }

    private async Task OpenCatalogAsync(string kind, GameInstance? instance)
        => await DialogAsync("下载资源", CatalogPage(kind, instance, false), "关闭");

    private Control CatalogPage(string kind, GameInstance? instance, bool embedded = true)
    {
        if (kind == "modpack") instance = null;
        var source = Choices(["modrinth", "curseforge"]); var query = Input("中英文搜索");
        var sort = Choices(["热门／相关", "最近更新"]); var section = Choices(["全部分区", "优化分区", "PVP 分区", "实用分区", "冒险分区"]);
        var target = new ComboBox { ItemsSource = _model.Games, SelectedItem = instance, ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<GameInstance>((game, _) => Label(game is null ? "" : GameName(game))) };
        target.SelectionChanged += (_, _) => { instance = target.SelectedItem as GameInstance; if (instance is not null) _model.SelectedGame = instance; listReset(); };
        target.MinWidth = 210; target.MaxWidth = 260; target.IsVisible = kind != "modpack";
        var list = new StackPanel { Spacing = 12 }; var summary = Secondary("搜索中英文名称，查找兼容当前实例的资源。"); var page = 0;
        void listReset() { page = 0; }
        var catalog = new ResourceCatalog(_model.Launcher.Backend);
        async Task Search(CancellationToken ct)
        {
            var result = await catalog.SearchAsync(source.SelectedItem?.ToString() ?? "modrinth", kind, query.Text ?? "", instance, page, sort.SelectedIndex == 1, ct, new[] { "all", "optimization", "pvp", "utility", "adventure" }[Math.Max(0, section.SelectedIndex)]);
            list.Children.Clear(); summary.Text = $"第 {page + 1} 页 · 共 {result.Total} 项";
            foreach (var project in result.Rows)
            {
                var collect = Action("收藏到模组夹", () => CollectProjectAsync(project, instance)); collect.IsVisible = project.Kind == "mod";
                list.Children.Add(Card(Spaced(10, Between(Spaced(5, Label(project.Name, 19), Secondary(project.Author)), Action("选择版本", () => OpenProjectAsync(catalog, project, instance))),
                    Label(project.Description), Row(Action("原项目", () => DesktopIntegration.OpenAsync(project.PageUrl)), collect))));
            }
            if (result.Rows.Length == 0) list.Children.Add(Secondary("没有找到符合版本、加载器或搜索条件的项目。"));
        }
        var recommendations = TaskAction("推荐模组", async ct =>
        {
            var game = instance ?? throw new IOException("请选择目标实例。");
            var mods = await _model.Launcher.InvokeAsync("mods", LauncherService.Arguments(game), ct);
            var installed = Rows(mods, "mods").Select(row => S(row, "modId")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var found = await catalog.RecommendationsAsync(game, installed, ct); list.Children.Clear();
            foreach (var item in found) list.Children.Add(Card(VStack(Label(item.Project.Name, 20), Secondary(item.Reason), Row(Action("选择版本", () => OpenProjectAsync(catalog, item.Project, game)), Action("收藏到模组夹", () => CollectProjectAsync(item.Project, game))))));
            summary.Text = found.Length == 0 ? "没有找到尚未安装的兼容推荐。原版实例可先安装加载器。" : $"{found.Length} 个兼容推荐 · 已排除已安装模组";
        }); recommendations.IsVisible = kind == "mod";
        var search = TaskAction("搜索", ct => { page = 0; return Search(ct); }, true);
        var title = kind switch { "mod" => "模组", "resourcepack" => "资源包", "shader" => "光影", "world" => "地图", _ => "整合包" };
        var controls = Spaced(16, Between(Label(title, 26), target), Between(SearchField(query), search), Row(source, sort, section, recommendations));
        var pager = Between(summary, TaskAction("上一页", ct => { page = Math.Max(0, page - 1); return Search(ct); }), TaskAction("下一页", ct => { page++; return Search(ct); }));
        list.Children.Add(EmptyState("发现" + title, "选择来源和筛选条件，然后搜索。", "下载"));
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 16, MinHeight = embedded ? 0 : 400 };
        layout.Children.Add(controls); var scroller = Scroll(list); Grid.SetRow(scroller, 1); layout.Children.Add(scroller); Grid.SetRow(pager, 2); layout.Children.Add(pager);
        if (!embedded) return layout;
        var frame = Card(layout); frame.Padding = new Thickness(22); frame.Margin = new Thickness(20, 4, 20, 20); return frame;
    }

    private async Task OpenProjectAsync(ResourceCatalog catalog, CatalogProject project, GameInstance? instance)
    {
        var versions = await catalog.VersionsAsync(project, instance, CancellationToken.None);
        var picker = new ComboBox { ItemsSource = versions, SelectedIndex = 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<CatalogVersion>((version, _) => Label(version?.Name ?? "")) };
        await DialogAsync(project.Name, VStack(Label(project.Description), Field("兼容版本", picker)), "下载／安装", async () =>
        {
            if (picker.SelectedItem is not CatalogVersion version) throw new IOException("没有可用的兼容版本。");
            if (instance is null && project.Kind != "modpack") throw new IOException("请先在游戏库选择目标实例。");
            var success = await _model.RunAsync("下载 " + project.Name, async ct =>
            {
                var files = await catalog.PlanAsync(project, version, instance, ct);
                var staging = Path.Combine(HarborHost.Paths.Data, "staging", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(staging);
                var downloaded = new List<string>();
                foreach (var file in files)
                {
                    if (Path.GetFileName(file.Name) != file.Name || file.Name.Any(char.IsControl)) throw new IOException("下载文件名无效。");
                    var path = Path.Combine(staging, file.Name); await catalog.DownloadAsync(file, path, ct);
                    downloaded.Add(path);
                    if (project.Kind == "modpack")
                    {
                        await _model.Launcher.InvokeAsync("import", new Dictionary<string, object?> { ["file"] = path, ["name"] = project.Name + "-" + DateTime.Now.ToString("MMddHHmmss") }, ct);
                    }
                    if (project.Kind == "modpack") File.Delete(path);
                }
                if (project.Kind != "modpack")
                {
                    var pending = await _model.InstallQueue.EnqueueAsync(instance!, project.Kind switch { "mod" => "mods", "shader" => "shaderpacks", "world" => "saves", _ => "resourcepacks" }, downloaded, project.Name, ct);
                    _model.Status = await _model.InstallQueue.CommitAsync(pending.Id, ct) ? "资源已安装。" : "下载已完成，将在游戏退出后安装。";
                }
                _model.Refresh();
            });
            return success;
        });
    }
}
