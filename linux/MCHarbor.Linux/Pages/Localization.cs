using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private async Task<Control> LocalizationPageAsync(GameInstance instance, CancellationToken cancellation, string[]? sourcePaths = null)
    {
        var summary = Secondary("扫描实例以读取语言、任务与数据包。"); var sources = new ListBox { MinWidth = 230 };
        var entries = new ListBox { MinHeight = 60, ClipToBounds = true }; var original = Input("原文"); original.AcceptsReturn = true; original.IsReadOnly = true; original.Height = 60;
        var draft = Input("译文"); draft.AcceptsReturn = true; draft.Height = 60;
        var query = Input("语言键、原文或译文"); var missing = new CheckBox { Content = "仅看待翻译" };
        string? project = null; var selected = new HashSet<string>(); var offset = 0; var total = 0; var sequence = 0; var updating = false;
        var scope = new StackPanel { Spacing = 5 };
        Dictionary<string, object?> Args(bool scoped = false)
        {
            var args = LauncherService.Arguments(instance); args["project"] = project;
            if (scoped) { if (selected.Count == 0) throw new IOException("请选择文字来源。"); args["selected"] = selected.ToArray(); }
            return args;
        }
        void SetProject(JsonObject data)
        {
            var previousSource = S(sources.SelectedItem as JsonObject, "id");
            var first = project is null; project = S(data, "project"); var rows = Rows(data, "sources");
            scope.Children.Clear();
            foreach (var row in rows)
            {
                var id = S(row, "id"); if (first && (sourcePaths is null ? S(row, "enabled") != "false" : sourcePaths.Contains(S(row, "path")))) selected.Add(id);
                var toggle = new CheckBox { Content = S(row, "name") + " · " + S(row, "translated") + "/" + S(row, "entries"), IsChecked = selected.Contains(id), Tag = "language-source:" + S(row, "path") };
                toggle.IsCheckedChanged += (_, _) => { if (toggle.IsChecked == true) selected.Add(id); else selected.Remove(id); };
                scope.Children.Add(toggle);
            }
            updating = true; sources.ItemsSource = rows;
            sources.ItemTemplate = new FuncDataTemplate<JsonObject>((item, _) => VStack(Label(S(item, "name")), Secondary(S(item, "translated") + " / " + S(item, "entries"))));
            var initial = rows.FirstOrDefault(row => S(row, "id") == previousSource) ?? rows.FirstOrDefault(row => selected.Contains(S(row, "id"))) ?? rows.FirstOrDefault(); sources.SelectedItem = initial; updating = false;
        }
        async Task Read(CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(project) || sources.SelectedItem is not JsonObject source) return;
            var requestSequence = ++sequence; var args = Args(); args["resource"] = S(source, "id"); args["query"] = query.Text;
            args["missing"] = missing.IsChecked == true; args["offset"] = offset; args["pageSize"] = 200;
            var result = await _model.Launcher.InvokeAsync("langRead", args, ct); if (sequence != requestSequence) return;
            total = result["total"]?.GetValue<int>() ?? 0; offset = result["offset"]?.GetValue<int>() ?? offset; entries.ItemsSource = Rows(result, "entries");
            entries.SelectedIndex = total > 0 ? 0 : -1;
            summary.Text = total == 0 ? "0 条" : $"{offset + 1}–{Math.Min(offset + 200, total)} / {total} 条";
        }
        entries.ItemTemplate = new FuncDataTemplate<JsonObject>((row, _) => Spaced(5, Label(S(row, "key"), 12), Secondary(S(row, "translation").Length > 0 ? S(row, "translation") : S(row, "source"))));
        entries.SelectionChanged += (_, _) => { if (entries.SelectedItem is JsonObject entry) { original.Text = S(entry, "source"); draft.Text = S(entry, "translation"); } };
        sources.SelectionChanged += async (_, _) => { if (!updating) await Run("读取语言", ct => { offset = 0; return Read(ct); }); };
        var actions = Row(TaskAction("扫描全部文字", async ct => { var result = await _model.Launcher.InvokeAsync("langScan", LauncherService.Arguments(instance), ct); selected.Clear(); project = null; SetProject(result); await Read(ct); }, true),
            Action("选择范围", async () => { await DialogAsync("全部或部分文字来源", scope, "确定"); }),
            TaskAction("CFPA 社区补全", async ct => { var result = await _model.Launcher.InvokeAsync("langTranslate", Args(true), ct); if (result["project"] is JsonObject updated) SetProject(updated); await Read(ct); }),
            TaskAction("在线补译", async ct => { await TranslateProjectAsync(project ?? throw new IOException("请先扫描实例。"), selected.ToArray(), false, ct); await Read(ct); }),
            TaskAction("本机补译", async ct => { await TranslateProjectAsync(project ?? throw new IOException("请先扫描实例。"), selected.ToArray(), true, ct); await Read(ct); }),
            TaskAction("导入译文", async ct =>
            {
                var file = await PickFileAsync(".zip", ".json", ".lang"); if (file is null) return;
                var args = Args(true); args["file"] = file; var imported = await _model.Launcher.InvokeAsync("langImport", args, ct);
                if (imported["project"] is JsonObject updated) SetProject(updated); await Read(ct);
            }), Action("导出资源包", () => Export(false)), Action("提取给 AI", () => Export(true)),
            TaskAction("应用任务／数据包", async ct =>
            {
                var args = Args(true);
                await DialogAsync("应用任务和数据包译文", Secondary("先校验源文件修订并备份，再原子写回。请先退出游戏。"), "备份并应用", async () =>
                {
                    var result = await _model.Launcher.WriteInstanceAsync(instance, () => _model.Launcher.InvokeAsync("langApply", args, ct), ct);
                    _model.Status = "已应用，备份：" + S(result, "backup"); return true;
                });
            }));
        async Task Export(bool sourceOnly)
        {
            var output = await SaveFileAsync(instance.Id + (sourceOnly ? "-AI原文.zip" : "-汉化.zip")); if (output is null) return;
            var name = Input("资源包名称", GameName(instance) + " 汉化"); var format = Input("资源包格式号");
            await DialogAsync("导出汉化", VStack(Field("名称", name), Field("格式号（留空使用检测值）", format)), "导出", async () =>
            {
                var args = Args(true); args["output"] = output; args["packName"] = name.Text; args["mode"] = sourceOnly ? "source" : "translated";
                if (!string.IsNullOrWhiteSpace(format.Text)) args["packFormat"] = double.Parse(format.Text, System.Globalization.CultureInfo.InvariantCulture);
                await _model.Launcher.InvokeAsync("langExport", args); _model.Status = "已导出：" + output; return true;
            });
        }
        var layout = new Grid { ColumnDefinitions = new("230,*"), ColumnSpacing = 16 };
        layout.Children.Add(sources);
        var editor = new Grid { RowDefinitions = new("Auto,*,Auto,Auto,Auto"), RowSpacing = 6 };
        editor.Children.Add(Between(SearchField(query), missing, TaskAction("筛选", ct => { offset = 0; return Read(ct); })));
        Grid.SetRow(entries, 1); editor.Children.Add(entries);
        var pager = Between(Secondary(""), TaskAction("上一页", ct => { offset = Math.Max(0, offset - 200); return Read(ct); }), TaskAction("下一页", ct => { if (offset + 200 < total) offset += 200; return Read(ct); }));
        Grid.SetRow(pager, 2); editor.Children.Add(pager);
        var fields = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 12 }; fields.Children.Add(Field("原文", original)); var translation = Field("译文", draft); Grid.SetColumn(translation, 1); fields.Children.Add(translation);
        Grid.SetRow(fields, 3); editor.Children.Add(fields);
        var save = TaskAction("保存译文", async ct =>
            {
                if (entries.SelectedItem is not JsonObject entry || sources.SelectedItem is not JsonObject resource) throw new IOException("请选择条目。");
                var args = Args(); args["resource"] = S(resource, "id"); args["entry"] = S(entry, "id"); args["translation"] = draft.Text;
                var saved = await _model.Launcher.InvokeAsync("langSave", args, ct);
                if (saved["project"] is JsonObject updated) SetProject(updated); await Read(ct);
            }, true); save.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right; Grid.SetRow(save, 4); editor.Children.Add(save);
        Grid.SetColumn(editor, 1); layout.Children.Add(editor);
        var existing = await _model.Launcher.InvokeAsync("langOpen", LauncherService.Arguments(instance), cancellation);
        if (sourcePaths is not null)
        {
            var scanned = await _model.Launcher.InvokeAsync("langScan", LauncherService.Arguments(instance), cancellation); SetProject(scanned); await Read(cancellation);
        }
        else if (existing["project"] is JsonObject saved && saved.Count > 0) { SetProject(saved); await Read(cancellation); }
        var buttons = actions.Children.OfType<Button>().ToArray(); actions.Children.Remove(buttons[0]); actions.Children.Remove(buttons[1]);
        var toolbar = Between(summary, buttons[0], buttons[1], More(buttons.Skip(2).ToArray()));
        var page = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 16 }; page.Children.Add(toolbar); Grid.SetRow(layout, 1); page.Children.Add(layout); return page;
    }
}
