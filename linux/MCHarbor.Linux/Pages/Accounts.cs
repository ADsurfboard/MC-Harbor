using Avalonia.Controls;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;
using System.Text.Json.Nodes;
using MCHarbor.Linux.Controls;
using Avalonia;
using Avalonia.Layout;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, string> _accountPortraitPaths = [];
    private Control AccountsPage()
    {
        var panel = Spaced(24, Between(Label("账号", 34), Action("皮肤库", OpenSkinLibraryAsync),
            More(Action("导入加密登录包", ImportAccountBundleAsync), Action("导出加密登录包", ExportAccountBundleAsync),
                Action("导入 HMCL", async () => { var source = await PickFolderAsync(); if (source is not null) await Run("导入 HMCL 账号", async ct => { var count = await _model.Launcher.ImportAccountsAsync(source, ct); _model.Refresh(); await NavigateAsync("账号"); _model.Status = $"已导入 {count} 个账号。"; }); }))));
        var roster = new StackPanel { Spacing = 9 }; var portraits = new Dictionary<string, SkinHead>();
        foreach (var account in _model.Accounts)
        {
            var portrait = new SkinHead(_accountPortraitPaths.GetValueOrDefault(account.Id)) { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center };
            portraits[account.Id] = portrait;
            var row = new Grid { ColumnDefinitions = new("48,*,18") }; row.Children.Add(portrait);
            var name = Label(account.Name, 14); name.MaxLines = 1; name.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
            var description = Spaced(5, name, Secondary(account.KindLabel)); Grid.SetColumn(description, 1); row.Children.Add(description);
            if (account.Id == _model.SelectedAccount?.Id) { var check = Label("✓"); Grid.SetColumn(check, 2); row.Children.Add(check); }
            var choose = Action(account.Name, () => { HarborHost.SetPreference("selectedAccount", account.Id); _model.Refresh(); return NavigateAsync("账号"); });
            choose.Content = row; choose.Padding = new Thickness(15); choose.HorizontalContentAlignment = HorizontalAlignment.Stretch; choose.HorizontalAlignment = HorizontalAlignment.Stretch;
            choose.Classes.Add("category"); choose.Classes.Set("selected", account.Id == _model.SelectedAccount?.Id); choose.Tag = "account:" + account.Id; roster.Children.Add(choose);
        }
        if (_model.Accounts.Count > 0)
        {
            var list = Card(roster); list.Padding = new Thickness(10); list.CornerRadius = new CornerRadius(24); list.VerticalAlignment = VerticalAlignment.Top;
            var columns = new Grid { ColumnDefinitions = new("240,*"), ColumnSpacing = 22 }; columns.Children.Add(list);
            var account = _model.SelectedAccount ?? _model.Accounts[0]; var details = AccountDetails(account, path =>
            {
                _accountPortraitPaths[account.Id] = path; if (portraits.TryGetValue(account.Id, out var head)) head.SetSkin(path); UpdateAccountBadge();
            }); Grid.SetColumn(details, 1); columns.Children.Add(details); panel.Children.Add(columns);
        }
        else panel.Children.Add(EmptyState("添加你的游戏账号", "登录 Microsoft、添加离线账号，或连接第三方认证。", "账号"));
        var logins = new AdaptiveGrid { Minimum = 220, Maximum = 1000, Gap = 14 };
        foreach (var (kind, title, detail) in new[] { ("microsoft", "Microsoft", "使用正版 Minecraft 账号"), ("offline", "离线账号", "使用本地玩家身份"), ("external", "第三方认证", "连接 LittleSkin 等认证服务") })
            logins.Children.Add(Card(Spaced(10, Label(title, 18), Secondary(detail), Action(kind == "offline" ? "添加离线账号" : "登录", () => AddAccountAsync(kind), kind == "microsoft"))));
        panel.Children.Add(logins);
        if (!_model.AccountStore.PersistentSecrets) panel.Children.Add(Secondary("在线凭据当前仅保留本次会话；启用桌面钥匙环后可持久保存。"));
        return PageScroll(panel);
    }

    private Control AccountDetails(StoredAccount account, Action<string> skinLoaded)
    {
        var preview = new SkinViewport { Width = double.NaN, Height = 335, HorizontalAlignment = HorizontalAlignment.Stretch }; preview.SetSkin("", null, false); _pageResources.Add(preview);
        var profile = new JsonObject(); string? draft = null; var active = false; var info = Secondary("默认 Minecraft 皮肤");
        var model = Choices(["标准", "纤细"]); model.Width = 170;
        model.SelectionChanged += (_, _) => preview.Slim = model.SelectedIndex == 1;
        void Reset() { draft = null; model.SelectedIndex = S(profile, "model") == "slim" ? 1 : 0; preview.SetSkin(S(profile, "skinPath"), S(profile, "capePath"), model.SelectedIndex == 1); }
        async Task Load(CancellationToken ct, bool refresh = false)
        {
            var result = await _model.Launcher.AccountOperationAsync(account, "profile", new() { ["refresh"] = refresh }, ct);
            if (!active) return; profile = result; Reset(); skinLoaded(S(profile, "skinPath")); info.Text = account.Uuid;
        }
        var apply = TaskAction("应用皮肤", async ct =>
        {
            var path = draft ?? S(profile, "skinPath"); if (path.Length == 0) throw new IOException("请选择皮肤文件。");
            await _model.Launcher.AccountOperationAsync(account, "applySkin", new Dictionary<string, object?> { ["skinFile"] = path, ["slim"] = model.SelectedIndex == 1 }, ct);
            await Load(ct);
        }, true);
        var details = Card(Spaced(18, Between(Spaced(5, Label(account.Name, 27), Secondary(account.KindLabel)), TaskAction("刷新皮肤", ct => Load(ct, true)), More(Action("移除账号", async () =>
        {
            await DialogAsync("移除账号", Secondary("移除此启动器保存的账号身份和凭据。"), "移除", async () => { await _model.AccountStore.RemoveAsync(account); _model.Refresh(); await NavigateAsync("账号"); return true; });
        }))), preview, Segments(["静止", "旋转", "行走"], index => preview.Motion = index),
            Row(Secondary("模型"), model), Between(Action("导入皮肤", async () =>
            {
                var selected = await PickFileAsync(".png"); if (selected is null || !active) return;
                LittleSkinClient.ValidateSkin(await File.ReadAllBytesAsync(selected)); draft = selected; preview.SetSkin(draft, S(profile, "capePath"), model.SelectedIndex == 1); info.Text = "预览尚未应用";
            }), Action("取消预览", () => { Reset(); return Task.CompletedTask; }), apply), info));
        details.Padding = new Thickness(24); details.CornerRadius = new CornerRadius(26);
        details.AttachedToVisualTree += async (_, _) => { active = true; await Run("读取皮肤", ct => Load(ct)); };
        details.DetachedFromVisualTree += (_, _) => active = false; return details;
    }

    private async Task AddAccountAsync(string kind)
    {
        var name = Input("用户名或邮箱"); var password = Input("密码", secret: true); var server = Input("认证服务器 API", "https://littleskin.cn/api/yggdrasil");
        var profiles = Choices([]); JsonObject? pending = null;
        var form = kind == "microsoft" ? VStack(Secondary("使用 Microsoft 设备码登录。设备码会在登录期间显示；完成浏览器认证后返回这里。"))
            : kind == "offline" ? VStack(Field("离线用户名（3–16 位）", name)) : VStack(Field("认证服务器", server), Field("账号", name), Field("密码", password), Field("角色", profiles));
        await DialogAsync(kind == "microsoft" ? "Microsoft 登录" : kind == "offline" ? "添加离线账号" : "外置登录", form, "登录／添加", async () =>
        {
            var args = new Dictionary<string, object?> { ["username"] = name.Text, ["password"] = password.Text, ["server"] = server.Text,
                ["clientID"] = HarborHost.GetPreference("microsoftClientID") };
            if (pending is not null && profiles.SelectedIndex >= 0) args["profile"] = S(Rows(pending, "profiles")[profiles.SelectedIndex], "id");
            JsonObject? result = null;
            if (!await _model.RunAsync("账号认证", async ct => result = await _model.Launcher.LoginAsync(kind, args, ct))) return false;
            if (result is null) throw new IOException("认证未返回账号。");
            if (result["profiles"] is JsonArray)
            {
                pending = result; profiles.ItemsSource = Rows(result, "profiles").Select(row => S(row, "name")).ToArray(); profiles.SelectedIndex = 0;
                return false;
            }
            password.Text = ""; _model.Refresh();
            var id = S(result["metadata"], "id"); if (id.Length > 0) HarborHost.SetPreference("selectedAccount", id);
            _model.Refresh(); await NavigateAsync("账号"); return true;
        });
        password.Text = "";
    }

    private async Task ImportAccountBundleAsync()
    {
        var path = await PickFileAsync(".json"); if (path is null) return; var passphrase = Input("迁移口令", secret: true);
        await DialogAsync("导入加密登录包", Field("口令", passphrase), "导入", async () =>
        {
            var payload = AccountMigrationBundle.Decrypt(await File.ReadAllBytesAsync(path), passphrase.Text ?? "");
            foreach (var row in Rows(payload, "accounts")) await _model.AccountStore.SaveAsync(row);
            passphrase.Text = ""; _model.Refresh(); await NavigateAsync("账号"); return true;
        }); passphrase.Text = "";
    }

    private async Task ExportAccountBundleAsync()
    {
        var passphrase = Input("至少 12 个字符", secret: true); var confirmation = Input("重复迁移口令", secret: true);
        var selection = _model.Accounts.Where(account => account.Kind != "offline").Select(account =>
            (Account: account, Toggle: new CheckBox { Content = account.Name, IsChecked = true })).ToArray();
        var form = VStack(selection.Select(row => (Control)row.Toggle).ToArray()); form.Children.Add(Field("迁移口令", passphrase)); form.Children.Add(Field("确认口令", confirmation));
        await DialogAsync("导出加密登录包", form, "导出", async () =>
        {
            if (passphrase.Text != confirmation.Text) throw new IOException("两次迁移口令不一致。");
            var selected = selection.Where(row => row.Toggle.IsChecked == true).Select(row => row.Account).ToArray();
            if (selected.Length == 0) throw new IOException("请选择账号。");
            var path = await SaveFileAsync("MC-Harbor-accounts.json"); if (path is null) return false;
            var payload = await _model.AccountStore.ExportPayloadAsync(selected);
            AtomicFile.Write(path, AccountMigrationBundle.Encrypt(payload, passphrase.Text ?? "")); passphrase.Text = confirmation.Text = ""; return true;
        }); passphrase.Text = confirmation.Text = "";
    }

    private async Task OpenAccountSkinAsync(StoredAccount account)
    {
        var profile = await _model.Launcher.AccountOperationAsync(account, "profile");
        var preview = new SkinViewport(); preview.SetSkin(S(profile, "skinPath"), S(profile, "capePath"), S(profile, "model") == "slim");
        var model = Choices(["标准", "纤细"], S(profile, "model") == "slim" ? 1 : 0); var motion = Choices(["静止", "旋转", "行走"]);
        motion.SelectionChanged += (_, _) => preview.Motion = motion.SelectedIndex;
        model.SelectionChanged += (_, _) => preview.Slim = model.SelectedIndex == 1;
        string? selected = null;
        await DialogAsync(account.Name + " · 皮肤", VStack(preview, Row(Field("模型", model), Field("预览", motion)),
            Action("导入皮肤", async () => { selected = await PickFileAsync(".png"); if (selected is not null) preview.SetSkin(selected, S(profile, "capePath"), model.SelectedIndex == 1); })), "应用皮肤", async () =>
        {
            var path = selected ?? S(profile, "skinPath"); if (path.Length == 0) throw new IOException("请选择皮肤文件。");
            await _model.Launcher.AccountOperationAsync(account, "applySkin", new Dictionary<string, object?> { ["skinFile"] = path, ["slim"] = model.SelectedIndex == 1 }); return true;
        }); preview.Dispose();
    }

    private async Task OpenSkinLibraryAsync()
    {
        var query = Input("搜索皮肤"); var list = new StackPanel { Spacing = 10 }; var page = 1;
        var favorites = new CheckBox { Content = "只看收藏" };
        async Task Search(CancellationToken ct)
        {
            LittleSkinEntry[] rows;
            if (favorites.IsChecked == true) rows = LittleSkinClient.ReadFavorites();
            else rows = (await LittleSkinClient.SearchAsync(query.Text ?? "", page, true)).Rows;
            list.Children.Clear(); foreach (var entry in rows)
            {
                list.Children.Add(Card(VStack(Label(entry.Name, 18), Secondary(entry.Author), Row(Action("收藏／取消收藏", () => { LittleSkinClient.ToggleFavorite(entry); return Task.CompletedTask; }),
                    TaskAction("下载并预览", async cancellation =>
                    {
                        var path = await LittleSkinClient.GetSkinAsync(entry);
                        var preview = new SkinViewport(); preview.SetSkin(path, null, entry.Slim);
                        await DialogAsync(entry.Name, preview, "应用到当前账号", async () =>
                        {
                            var account = _model.SelectedAccount ?? throw new IOException("请先选择账号。");
                            await _model.Launcher.AccountOperationAsync(account, "applySkin", new Dictionary<string, object?> { ["skinFile"] = path, ["slim"] = entry.Slim }); return true;
                        }); preview.Dispose();
                    })))));
            }
        }
        await DialogAsync("皮肤库", VStack(query, favorites, Row(TaskAction("搜索", ct => { page = 1; return Search(ct); }, true),
            TaskAction("上一页", ct => { page = Math.Max(1, page - 1); return Search(ct); }), TaskAction("下一页", ct => { page++; return Search(ct); })), list), "关闭");
    }
}
