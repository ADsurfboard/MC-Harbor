using Avalonia.Controls;
using Avalonia.Controls.Templates;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;
using Avalonia;
using Avalonia.Layout;
using MCHarbor.Linux.Controls;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private Control CollectionsPage()
    {
        var panel = Spaced(24, Between(Spaced(7, Label("模组夹", 34), Secondary("收藏常用模组，按实例版本导入。")), Action("新建模组夹", async () =>
        {
            var name = Input("模组夹名称");
            await DialogAsync("新建模组夹", name, "创建", () =>
            {
                if (string.IsNullOrWhiteSpace(name.Text)) throw new IOException("请输入名称。");
                ModFolderStore.Write(ModFolderStore.Read().Append(new ModFolder(Guid.NewGuid(), name.Text.Trim(), [])).ToArray());
                _ = NavigateAsync("模组夹"); return Task.FromResult(true);
            });
        }, true)));
        var folders = ModFolderStore.Read(); var grid = new AdaptiveGrid { Minimum = 250, Maximum = 1000, Gap = 20 };
        foreach (var folder in folders)
        {
            var art = new CollectionFolderArt { Height = 160 };
            var open = Action("打开", () => OpenCollectionAsync(folder.Id)); open.Content = art; open.Background = Avalonia.Media.Brushes.Transparent; open.BorderThickness = new Thickness(0); open.Padding = new Thickness(0); open.HorizontalAlignment = HorizontalAlignment.Stretch; open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var details = Between(Spaced(5, Label(folder.Name, 18), Secondary(folder.EntryCountLabel)), More(Action("重命名", () => RenameCollectionAsync(folder)), Action("删除", async () =>
            {
                await DialogAsync("删除模组夹", Secondary("移除收藏清单，已安装的实例模组保留。"), "删除", () =>
                { ModFolderStore.Write(ModFolderStore.Read().Where(item => item.Id != folder.Id).ToArray()); _ = NavigateAsync("模组夹"); return Task.FromResult(true); });
            })));
            var card = Card(Spaced(12, open, details)); card.Padding = new Thickness(18); grid.Children.Add(card);
        }
        if (folders.Length == 0) panel.Children.Add(EmptyState("还没有模组夹", "从下载详情收藏模组，或在实例内批量收藏。", "模组夹"));
        panel.Children.Add(grid); return PageScroll(panel);
    }

    private async Task RenameCollectionAsync(ModFolder folder)
    {
        var input = Input("名称", folder.Name);
        await DialogAsync("重命名模组夹", input, "保存", () =>
        {
            if (string.IsNullOrWhiteSpace(input.Text)) throw new IOException("请输入名称。");
            ModFolderStore.Write(ModFolderStore.Read().Select(item => item.Id == folder.Id ? item with { Name = input.Text.Trim() } : item).ToArray());
            _ = NavigateAsync("模组夹"); return Task.FromResult(true);
        });
    }

    private async Task OpenCollectionAsync(Guid id)
    {
        var folder = ModFolderStore.Read().First(item => item.Id == id);
        var list = new ListBox { ItemsSource = folder.Entries, SelectionMode = SelectionMode.Multiple, MinHeight = 260,
            ItemTemplate = new FuncDataTemplate<ModFolderEntry>((entry, _) => VStack(Label(entry?.Name ?? ""), Secondary(entry?.Details ?? ""))) };
        var destination = new ComboBox { ItemsSource = _model.Games, SelectedItem = _model.SelectedGame,
            ItemTemplate = new FuncDataTemplate<GameInstance>((game, _) => Label(game is null ? "" : GameName(game))) };
        await DialogAsync(folder.Name, VStack(Row(Action("导入本地模组", async () =>
        {
            var file = await PickFileAsync(".jar"); if (file is null) return;
            var entry = await ModFolderStore.CollectAsync(file, Path.GetFileNameWithoutExtension(file), null, null, CancellationToken.None);
            UpdateFolder(id, entries => entries.Where(item => item.Id != entry.Id).Append(entry).ToArray());
            list.ItemsSource = ModFolderStore.Read().First(item => item.Id == id).Entries;
        }), Action("移除选中", () =>
        {
            var selected = list.SelectedItems?.OfType<ModFolderEntry>().Select(item => item.Id).ToHashSet() ?? [];
            UpdateFolder(id, entries => entries.Where(item => !selected.Contains(item.Id)).ToArray());
            list.ItemsSource = ModFolderStore.Read().First(item => item.Id == id).Entries; return Task.CompletedTask;
        })), list, Field("目标实例", destination), TaskAction("导入选中到实例", async ct =>
        {
            var game = destination.SelectedItem as GameInstance ?? throw new IOException("请选择目标实例。");
            var selected = list.SelectedItems?.OfType<ModFolderEntry>().ToArray() ?? [];
            if (selected.Length == 0) throw new IOException("请选择模组。");
            foreach (var entry in selected)
            {
                if (entry.Project is { } project) await OpenProjectAsync(new ResourceCatalog(_model.Launcher.Backend), project, game);
                else await _model.Launcher.WriteInstanceAsync(game, async () =>
                {
                    var root = Path.Combine(game.RunDirectory, "mods"); Directory.CreateDirectory(root);
                    var filename = entry.FileName ?? entry.Name + ".jar";
                    var target = InstanceFiles.Child(root, Path.Combine(root, filename), true);
                    await ModFolderStore.CopyToAsync(entry, target, ct); return true;
                }, ct);
            }
            _model.Status = "选中模组已导入。";
        }, true)), "关闭");
    }

    private static void UpdateFolder(Guid id, Func<ModFolderEntry[], ModFolderEntry[]> update) =>
        ModFolderStore.Write(ModFolderStore.Read().Select(folder => folder.Id == id ? folder with { Entries = update(folder.Entries) } : folder).ToArray());

    private async Task CollectProjectAsync(CatalogProject project, GameInstance? game)
    {
        if (project.Kind != "mod") throw new IOException("模组夹用于收藏模组。");
        await SelectCollectionAsync(folder =>
        {
            var entry = new ModFolderEntry(project.Source + ":" + project.Id, project.Name, null, project, game?.Version, game?.Loader);
            UpdateFolder(folder.Id, entries => entries.Where(item => item.Id != entry.Id).Append(entry).ToArray()); return Task.CompletedTask;
        });
    }

    private async Task SelectCollectionAsync(Func<ModFolder, Task> save)
    {
        var rows = ModFolderStore.Read();
        var picker = new ComboBox { ItemsSource = rows, SelectedIndex = 0, ItemTemplate = new FuncDataTemplate<ModFolder>((folder, _) => Label(folder?.Name ?? "")) };
        var name = Input("或新建模组夹");
        await DialogAsync("收藏到模组夹", VStack(picker, name), "收藏", async () =>
        {
            var selected = picker.SelectedItem as ModFolder;
            if (!string.IsNullOrWhiteSpace(name.Text))
            {
                selected = new ModFolder(Guid.NewGuid(), name.Text.Trim(), []); ModFolderStore.Write(ModFolderStore.Read().Append(selected).ToArray());
            }
            await save(selected ?? throw new IOException("请选择或新建模组夹。")); return true;
        });
    }
}
