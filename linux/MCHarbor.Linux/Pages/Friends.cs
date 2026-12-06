using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Threading;
using Avalonia.Input.Platform;
using MCHarbor.Core.Services;
using MCHarbor.Linux.Platform;
using Avalonia;
using Avalonia.Layout;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private FriendsClient? _friendsClient;
    private FriendsSnapshot? _friendsSnapshot;
    private CancellationTokenSource? _friendsLifetime;
    private readonly Dictionary<string, string> _chatDrafts = [];
    private string? _chatPeer;
    private readonly Dictionary<string, (string Text, string Id)> _pendingMessages = [];

    private Control FriendsPage()
    {
        _friendsLifetime?.Cancel();
        var identity = Secondary(_friendsSnapshot?.Me.Label ?? "创建好友身份，或使用恢复密钥登录。");
        var friendList = new ListBox { MinHeight = 130, MaxHeight = 420,
            ItemTemplate = new FuncDataTemplate<FriendIdentity>((friend, _) => VStack(Label(friend is null ? "" : string.IsNullOrWhiteSpace(HarborHost.GetPreference("friendNote:" + friend.Id)) ? friend.Name : HarborHost.GetPreference("friendNote:" + friend.Id)), Secondary(friend?.Code ?? ""))) };
        var requests = new ListBox { MaxHeight = 120, ItemTemplate = friendList.ItemTemplate };
        var sent = new ListBox { MaxHeight = 120, ItemTemplate = friendList.ItemTemplate };
        var messages = new StackPanel { Spacing = 10 }; var draft = Input("消息（最多 2000 字符）"); draft.AcceptsReturn = true; draft.MaxLength = 2000; draft.Height = 72;
        var status = Secondary("");
        var chatTitle = Label("我的最近游戏", 23); var updating = false; var initialized = false;
        void Update()
        {
            var selected = (friendList.SelectedItem as FriendIdentity)?.Id ?? _chatPeer; var snapshot = _friendsSnapshot;
            identity.Text = snapshot?.Me.Label ?? "尚未连接好友身份";
            updating = true; friendList.ItemsSource = snapshot?.Friends ?? [];
            friendList.SelectedItem = snapshot?.Friends.FirstOrDefault(friend => friend.Id == selected);
            updating = false;
            if (!initialized)
            {
                _chatPeer = (friendList.SelectedItem as FriendIdentity)?.Id;
                draft.Text = _chatPeer is null ? "" : _chatDrafts.GetValueOrDefault(_chatPeer, HarborHost.GetPreference("chatDraft:" + _chatPeer)); initialized = true;
            }
            requests.ItemsSource = snapshot?.Requests ?? [];
            sent.ItemsSource = snapshot?.Sent ?? [];
        }
        async Task ReadChat(CancellationToken ct)
        {
            if (friendList.SelectedItem is not FriendIdentity friend || _friendsClient is null)
            {
                chatTitle.Text = "我的最近游戏"; messages.Children.Clear();
                foreach (var record in PlayHistoryStore.Read()) messages.Children.Add(Card(Label(record.Instance + " · " + record.Seconds / 60 + " 分钟")));
                if (messages.Children.Count == 0) messages.Children.Add(EmptyState("暂无游玩记录", "选择好友开始聊天，或从游戏库启动游戏。", "好友"));
                return;
            }
            chatTitle.Text = friend.Name;
            var current = friend.Id; var rows = await _friendsClient.ReadChatAsync(current, ct);
            if (_chatPeer != current) return;
            messages.Children.Clear();
            foreach (var message in rows)
            {
                var entry = VStack(Secondary(message.Sender == _friendsSnapshot?.Me.Id ? "我" : friend.Name), Label(message.Text));
                if (message.Invite is { } invite) entry.Children.Add(Action("加入邀请 · " + invite.Target, async () =>
                {
                    if (invite.Transport == "terracotta") await OpenRoomAsync(invite.Target);
                    else if (invite.Transport == "address")
                    {
                        var game = _model.SelectedGame ?? throw new IOException("请先选择实例。");
                        if (await DialogAsync("加入服务器", Secondary($"使用 {GameName(game)} 加入 {invite.Target}。请核对游戏版本与加载器。"), "加入"))
                            await Run("加入服务器", ct => LaunchGameAsync(game, MinecraftAddress.Parse(invite.Target), ct));
                    }
                }));
                messages.Children.Add(Card(entry));
            }
            HarborHost.SetPreference("chatRead:" + friend.Id, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
        }
        friendList.SelectionChanged += async (_, _) =>
        {
            if (updating) return;
            if (_chatPeer is not null) { _chatDrafts[_chatPeer] = draft.Text ?? ""; HarborHost.SetPreference("chatDraft:" + _chatPeer, draft.Text ?? ""); }
            _chatPeer = (friendList.SelectedItem as FriendIdentity)?.Id;
            draft.Text = _chatPeer is null ? "" : _chatDrafts.GetValueOrDefault(_chatPeer, HarborHost.GetPreference("chatDraft:" + _chatPeer));
            await Run("读取聊天", ReadChat);
        };
        async Task Refresh(CancellationToken ct)
        {
            if (_friendsClient is null) return;
            _friendsSnapshot = await _friendsClient.ReadFriendsAsync(ct); Update(); await ReadChat(ct);
            var inbox = await _friendsClient.CallAsync("inbox", cancellation: ct);
            var unread = (inbox as JsonArray ?? []).OfType<JsonObject>().Count(row => S(row, "sender") != _friendsSnapshot?.Me.Id
                && (row["created"]?.GetValue<double>() ?? 0) > (double.TryParse(HarborHost.GetPreference("chatRead:" + S(row, "peer")), out var read) ? read : 0));
            status.Text = unread > 0 ? $"{unread} 个会话有未读消息" : "已连接 · 消息已同步";
        }
        Update();
        var header = Between(Label("好友与最近游戏", 32), Action("身份与恢复密钥", () => ConfigureFriendsAsync(async () => { await Refresh(CancellationToken.None); })),
            TaskAction("刷新", Refresh), Action("复制好友码", async () => { if (_friendsSnapshot is not null && Clipboard is not null) await Clipboard.SetTextAsync(_friendsSnapshot.Me.Code); }));
        var code = Input("对方好友码");
        var actions = Row(code, TaskAction("添加好友", async ct => { await RequireFriends().CallAsync("friends/request", HttpMethod.Post, new { code = code.Text?.Trim() }, ct); code.Text = ""; await Refresh(ct); }),
            TaskAction("接受申请", async ct => { var friend = requests.SelectedItem as FriendIdentity ?? throw new IOException("请选择申请。"); await RequireFriends().CallAsync("friends/respond", HttpMethod.Post, new { id = friend.Id, accept = true }, ct); await Refresh(ct); }),
            TaskAction("拒绝申请", async ct => { var friend = requests.SelectedItem as FriendIdentity ?? throw new IOException("请选择申请。"); await RequireFriends().CallAsync("friends/respond", HttpMethod.Post, new { id = friend.Id, accept = false }, ct); await Refresh(ct); }));
        var send = TaskAction("发送", async ct =>
        {
            var friend = friendList.SelectedItem as FriendIdentity ?? throw new IOException("请选择好友。");
            if (string.IsNullOrWhiteSpace(draft.Text)) throw new IOException("请输入消息。");
            var text = draft.Text;
            if (!_pendingMessages.TryGetValue(friend.Id, out var pending) || pending.Text != text) _pendingMessages[friend.Id] = pending = (text, Guid.NewGuid().ToString());
            await RequireFriends().CallAsync("messages/" + friend.Id, HttpMethod.Post,
                new { id = pending.Id, kind = "text", text, invite = (object?)null }, ct);
            _pendingMessages.Remove(friend.Id);
            draft.Text = ""; HarborHost.SetPreference("chatDraft:" + friend.Id, ""); await ReadChat(ct);
        }, true);
        var extras = Row(Action("好友资料与共享", async () =>
        { var friend = friendList.SelectedItem as FriendIdentity ?? throw new IOException("请选择好友。"); await FriendDetailsAsync(friend); }),
            Action("发送联机邀请", async () =>
            {
                var friend = friendList.SelectedItem as FriendIdentity ?? throw new IOException("请选择好友。");
                var target = Input("服务器地址或陶瓦房间码"); var transport = Choices(["address", "terracotta"]);
                await DialogAsync("发送邀请", VStack(transport, target), "发送", async () =>
                {
                    var value = target.Text?.Trim() ?? ""; var type = transport.SelectedItem?.ToString() ?? "address";
                    if (type == "address") value = MinecraftAddress.Parse(value);
                    else if (!LinuxTerracottaClient.IsRoomCode(value)) throw new IOException("房间码无效。");
                    var game = _model.SelectedGame;
                    await RequireFriends().CallAsync("messages/" + friend.Id, HttpMethod.Post, new { id = Guid.NewGuid().ToString(), kind = "invite", text = "一起游玩",
                        invite = new FriendInvitation(type, value, game?.Id ?? "", game?.Version ?? "", game?.Loader ?? "") }); return true;
                });
            }));
        code.Width = 190;
        var friendSearch = Input("搜索昵称、备注或好友码");
        friendSearch.TextChanged += (_, _) =>
        {
            var query = friendSearch.Text ?? "";
            friendList.ItemsSource = (_friendsSnapshot?.Friends ?? []).Where(friend => (friend.Name + " " + friend.Code + " " + HarborHost.GetPreference("friendNote:" + friend.Id)).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        };
        var roster = Spaced(12, Label("好友", 16), friendSearch, friendList, new Expander { Header = "好友申请", Content = Spaced(12, requests, Label("已发送申请", 12), sent) });
        var rosterCard = Card(roster); rosterCard.Padding = new Thickness(14); rosterCard.VerticalAlignment = VerticalAlignment.Top;
        var conversation = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 16 };
        conversation.Children.Add(Spaced(12, chatTitle, extras)); var messageScroll = Scroll(messages); Grid.SetRow(messageScroll, 1); conversation.Children.Add(messageScroll);
        var composer = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 }; composer.Children.Add(draft); Grid.SetColumn(send, 1); composer.Children.Add(send); send.VerticalAlignment = VerticalAlignment.Bottom; Grid.SetRow(composer, 2); conversation.Children.Add(composer);
        extras.IsVisible = composer.IsVisible = friendList.SelectedItem is FriendIdentity;
        friendList.SelectionChanged += (_, _) => extras.IsVisible = composer.IsVisible = friendList.SelectedItem is FriendIdentity;
        var columns = new Grid { ColumnDefinitions = new("225,*"), ColumnSpacing = 22 }; columns.Children.Add(Scroll(rosterCard)); Grid.SetColumn(conversation, 1); columns.Children.Add(conversation);
        var panel = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 22, Margin = new Thickness(28, 14, 28, 28) };
        panel.Children.Add(header); var settings = Card(Spaced(12, identity, actions)); settings.Padding = new Thickness(18); Grid.SetRow(settings, 1); panel.Children.Add(settings);
        Grid.SetRow(columns, 2); panel.Children.Add(columns); Grid.SetRow(status, 3); panel.Children.Add(status);
        _ = ReadChat(CancellationToken.None);
        panel.AttachedToVisualTree += async (_, _) =>
        {
            if (_friendsClient is null)
            {
                await Run("恢复好友身份", async ct =>
                {
                    var origin = FriendsOrigin(); var token = await _model.Secrets.ReadAsync("friends:" + origin.AbsoluteUri, ct);
                    if (token is not null) { _friendsClient = new FriendsClient(origin, token); await Refresh(ct); }
                });
            }
            if (_friendsClient is not null) StartFriendsUpdates(Refresh);
        };
        panel.DetachedFromVisualTree += (_, _) => _friendsLifetime?.Cancel();
        return panel;
    }

    private FriendsClient RequireFriends() => _friendsClient ?? throw new IOException("请先创建或恢复好友身份。");
    private static Uri FriendsOrigin()
    {
        var configured = HarborHost.GetPreference("friendsEndpoint");
        if (configured.Length == 0)
            configured = JsonNode.Parse(File.ReadAllText(Path.Combine(HarborHost.ApplicationDirectory, "Assets", "Services.json")))?["friends"]?.GetValue<string>() ?? "";
        return FriendsClient.ParseEndpoint(configured);
    }
    private async Task ConfigureFriendsAsync(Func<Task> changed)
    {
        var endpoint = Input("好友服务地址", FriendsOrigin().AbsoluteUri); var nickname = Input("新身份昵称"); var key = Input("恢复密钥（留空创建身份）", secret: true);
        await DialogAsync("好友身份", VStack(Field("服务", endpoint), Field("昵称", nickname), Field("恢复密钥", key), Action("导出当前恢复密钥", async () =>
        {
            var origin = FriendsClient.ParseEndpoint(endpoint.Text ?? ""); var token = await _model.Secrets.ReadAsync("friends:" + origin.AbsoluteUri);
            if (token is null) throw new IOException("尚未保存恢复密钥。");
            var path = await SaveFileAsync("MC-Harbor-friend-recovery.txt"); if (path is not null) AtomicFile.Write(path, Encoding.UTF8.GetBytes(token));
        })), "连接／创建", async () =>
        {
            var origin = FriendsClient.ParseEndpoint(endpoint.Text ?? ""); var token = key.Text?.Trim();
            if (string.IsNullOrEmpty(token))
            {
                if (string.IsNullOrWhiteSpace(nickname.Text)) throw new IOException("请输入昵称或恢复密钥。");
                var registration = await new FriendsClient(origin, null).CallAsync("register", HttpMethod.Post, new { name = nickname.Text.Trim() });
                token = S(registration, "token");
            }
            if (token.Length is < 32 or > 256 || token.Any(char.IsWhiteSpace)) throw new IOException("恢复密钥无效。");
            await _model.Secrets.WriteAsync("friends:" + origin.AbsoluteUri, token);
            HarborHost.SetPreference("friendsEndpoint", origin.AbsoluteUri); key.Text = "";
            _friendsClient = new FriendsClient(origin, token); _friendsSnapshot = await _friendsClient.ReadFriendsAsync();
            await changed(); return true;
        }); key.Text = "";
    }

    private void StartFriendsUpdates(Func<CancellationToken, Task> refresh)
    {
        _friendsLifetime?.Cancel(); _friendsLifetime = new CancellationTokenSource(); var token = _friendsLifetime.Token;
        _ = PollAsync(); _ = SocketAsync();
        async Task PollAsync()
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
            try { while (await timer.WaitForNextTickAsync(token)) await Dispatcher.UIThread.InvokeAsync(() => refresh(token)); }
            catch (OperationCanceledException) { } catch (Exception error) { Dispatcher.UIThread.Post(() => _model.Status = "好友连接中断，可刷新重试：" + error.Message); }
        }
        async Task SocketAsync()
        {
            while (!token.IsCancellationRequested)
            {
                try { await RequireFriends().RunSocketAsync(_ => Dispatcher.UIThread.InvokeAsync(() => refresh(token)), token); }
                catch (NotSupportedException) { return; }
                catch (OperationCanceledException) { return; }
                catch (Exception) { }
                try { await Task.Delay(TimeSpan.FromSeconds(5), token); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task FriendDetailsAsync(FriendIdentity friend)
    {
        var note = Input("本机备注", HarborHost.GetPreference("friendNote:" + friend.Id)); var history = new StackPanel { Spacing = 10 };
        var sharing = new CheckBox { Content = "共享我的游戏记录", IsChecked = _friendsSnapshot?.Me.Sharing == true };
        var body = VStack(Label(friend.Label, 22), Field("备注", note), sharing, Row(TaskAction("读取共享记录", async ct =>
        {
            var data = await RequireFriends().CallAsync("history/" + friend.Id, cancellation: ct); history.Children.Clear(); history.Children.Add(Label(data?.ToJsonString(new() { WriteIndented = true }) ?? "对方尚未共享记录。"));
        }), TaskAction("上传我的游戏记录", async ct => { await RequireFriends().CallAsync("history", HttpMethod.Put, new { entries = PlayHistoryStore.Read() }, ct); }),
        TaskAction("共享当前皮肤", async ct =>
        {
            var account = _model.SelectedAccount ?? throw new IOException("请先选择游戏账号。"); var profile = await _model.Launcher.AccountOperationAsync(account, "profile", cancellation: ct);
            var bytes = await File.ReadAllBytesAsync(S(profile, "skinPath"), ct); LittleSkinClient.ValidateSkin(bytes);
            await RequireFriends().CallAsync("me", HttpMethod.Put, new { skin = Convert.ToBase64String(bytes), skinModel = S(profile, "model") }, ct);
        }), TaskAction("取消皮肤共享", ct => RequireFriends().CallAsync("me", HttpMethod.Put, new { clearSkin = true }, ct)),
        Action("查看共享皮肤", async () =>
        {
            var bytes = await RequireFriends().ReadSkinAsync(friend.Id);
            LittleSkinClient.ValidateSkin(bytes); var path = Path.Combine(HarborHost.Paths.Cache, "friend-" + friend.Id + ".png"); AtomicFile.Write(path, bytes);
            var preview = new Controls.SkinViewport(); preview.SetSkin(path, null, friend.SkinModel == "slim"); await DialogAsync(friend.Name, preview, "关闭"); preview.Dispose();
        })), history,
        Action("移除好友", async () =>
        {
            if (await DialogAsync("移除好友", Secondary("移除关系后双方将无法继续共享和聊天。"), "移除"))
                await RequireFriends().CallAsync("friends/" + friend.Id, HttpMethod.Delete);
        }));
        await DialogAsync("好友资料", body, "保存", async () =>
        {
            HarborHost.SetPreference("friendNote:" + friend.Id, note.Text ?? ""); await RequireFriends().CallAsync("me", HttpMethod.Put, new { sharing = sharing.IsChecked == true }); return true;
        });
    }
}
