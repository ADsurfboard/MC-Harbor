using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using MCHarbor.Core.Services;
using MCHarbor.Linux.Platform;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private LinuxTerracottaClient? _terracotta;
    private LinuxSakuraClient? _sakura;
    private CancellationTokenSource? _tunnelCancellation;
    private string _roomCode = "";
    private SakuraState? _sakuraState;
    private string _sakuraAddress = "";
    private bool _sakuraRunning;

    private Control MultiplayerPage()
    {
        var server = Input("服务器地址", HarborHost.GetPreference("lastServer")); var room = Input("陶瓦房间码");
        var state = Secondary(_roomCode.Length > 0 ? "当前房间：" + _roomCode : "尚未加入房间");
        var token = Input("Sakura Frp 访问密钥", secret: true);
        var nodes = new ComboBox { ItemTemplate = new FuncDataTemplate<SakuraNode>((node, _) => Label(node?.Name ?? "")) };
        var tunnels = new ComboBox { ItemTemplate = new FuncDataTemplate<SakuraTunnel>((tunnel, _) => Label(tunnel?.Label ?? "")) };
        var port = Input("游戏开放局域网后的端口");
        var publicGame = new CheckBox { Content = "公开服务器节点" }; var sakuraStatus = Secondary(_sakuraAddress.Length > 0 ? _sakuraAddress : "尚未连接 Sakura Frp");
        void FilterNodes() { nodes.ItemsSource = (_sakuraState?.Nodes ?? []).Where(node => publicGame.IsChecked != true || node.PublicGames).ToArray(); nodes.SelectedIndex = 0; }
        publicGame.IsCheckedChanged += (_, _) => FilterNodes();
        void SetSakura(SakuraState value) { _sakuraState = value; FilterNodes(); tunnels.ItemsSource = value.Tunnels; tunnels.SelectedIndex = 0; sakuraStatus.Text = "已登录 " + value.Name; }
        if (_sakuraState is { } saved) SetSakura(saved);
        var game = new ComboBox { ItemsSource = _model.Games, SelectedItem = _model.SelectedGame, MinWidth = 220,
            ItemTemplate = new FuncDataTemplate<MCHarbor.Core.Models.GameInstance>((item, _) => Label(item is null ? "" : GameName(item) + " · " + item.Version)) };
        game.SelectionChanged += (_, _) => _model.SelectedGame = game.SelectedItem as MCHarbor.Core.Models.GameInstance;
        var direct = Card(Spaced(17, Label("加入游戏", 19), Secondary("填写 Minecraft 服务器地址，并选择要使用的游戏实例。"), Between(server, Action("复制地址", async () => { var address = MinecraftAddress.Parse(server.Text ?? ""); if (Clipboard is not null) await Clipboard.SetTextAsync(address); })), Between(Field("使用实例", game), TaskAction("启动并加入", async ct =>
        {
            var address = MinecraftAddress.Parse(server.Text ?? ""); HarborHost.SetPreference("lastServer", address);
            await LaunchGameAsync(_model.SelectedGame ?? throw new IOException("请先在游戏库选择实例。"), address, ct);
        }, true))));
        var terracotta = Card(Spaced(17, Label("Terracotta 陶瓦联机", 19), Secondary("房主进入游戏并开放局域网后创建房间。"), room, state,
            Row(Action("创建房间", async () => { await OpenRoomAsync(null); state.Text = "房间：" + _roomCode; }),
                Action("加入房间", async () => { await OpenRoomAsync(room.Text?.Trim()); state.Text = "房间：" + _roomCode; }),
                Action("复制房间码", async () => { if (Clipboard is not null && _roomCode.Length > 0) await Clipboard.SetTextAsync(_roomCode); }),
                TaskAction("启动游戏并加入房间", async ct =>
                {
                    var current = await (_terracotta ?? throw new IOException("请先加入房间。")).GetStateAsync(ct);
                    if (string.IsNullOrWhiteSpace(current.Address)) throw new IOException("房间还没有可连接地址，请等待房主开放局域网。");
                    await LaunchGameAsync(_model.SelectedGame ?? throw new IOException("请先选择游戏实例。"), MinecraftAddress.Parse(current.Address), ct);
                }, true), TaskAction("刷新房间", async ct =>
                {
                    var result = await (_terracotta ?? throw new IOException("请先创建或加入房间。")).GetStateAsync(ct);
                    _roomCode = result.Code; state.Text = result.State + " · " + result.Code + " · " + result.Address + "\n" + string.Join("、", result.Members);
                }), Action("退出房间", async () => { if (_terracotta is not null) await _terracotta.DisposeAsync(); _terracotta = null; _roomCode = ""; state.Text = "已退出。"; }))));
        var sakura = Card(Spaced(17, Label("Sakura Frp 内网穿透", 19), Secondary("在游戏中对局域网开放，填写端口并创建 TCP 隧道。"), Between(token, TaskAction("连接／恢复 Sakura", async ct =>
            {
                _sakura ??= new LinuxSakuraClient(_model.Secrets); SetSakura(await _sakura.ConnectAsync(token.Text ?? "", ct)); token.Text = "";
            })), Row(Action("访问官网", () => DesktopIntegration.OpenAsync("https://www.natfrp.com/user/")), TaskAction("退出 Sakura", async ct =>
            {
                _tunnelCancellation?.Cancel(); if (_sakura is not null) await _sakura.LogoutAsync(ct);
                _sakura = null; _sakuraState = null; _sakuraAddress = ""; nodes.ItemsSource = null; tunnels.ItemsSource = null; sakuraStatus.Text = "已退出 Sakura Frp";
            })), Field("节点", nodes), publicGame, Field("已有隧道", tunnels), Between(Field("本机局域网端口", port), Action("读取游戏端口", () =>
            {
                port.Text = DetectLanPort(_model.SelectedGame ?? throw new IOException("请先选择游戏实例。")).ToString(); return Task.CompletedTask;
            })), sakuraStatus, Row(TaskAction("创建 TCP 隧道", async ct =>
            {
                if (!int.TryParse(port.Text, out var number)) throw new IOException("请输入局域网端口。");
                var node = nodes.SelectedItem as SakuraNode ?? throw new IOException("请选择节点。");
                SetSakura(await (_sakura ?? throw new IOException("请先连接 Sakura。")).CreateAsync(node, number, ct));
            }), TaskAction("启动选中隧道", async ct =>
            {
                if (_sakuraRunning) throw new IOException("已有隧道正在启动或运行，请先停止。");
                var tunnel = tunnels.SelectedItem as SakuraTunnel ?? throw new IOException("请选择隧道。");
                var allNodes = nodes.ItemsSource?.OfType<SakuraNode>() ?? [];
                var node = allNodes.FirstOrDefault(item => item.Id == tunnel.Node) ?? throw new IOException("隧道节点不可用。");
                _tunnelCancellation?.Dispose(); _tunnelCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct); _sakuraRunning = true;
                try
                {
                    await (_sakura ?? throw new IOException("请先连接 Sakura。")).RunAsync(tunnel, node, message => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    { _sakuraAddress = message ?? ""; sakuraStatus.Text = message ?? "Sakura 隧道已停止。"; _model.Status = sakuraStatus.Text; }), _tunnelCancellation.Token);
                }
                finally { _sakuraRunning = false; _sakuraAddress = ""; sakuraStatus.Text = "隧道已停止"; }
            }, true), Action("复制联机地址", async () =>
            {
                if (_sakuraAddress.Length == 0) throw new IOException("隧道尚未就绪。"); if (Clipboard is not null) await Clipboard.SetTextAsync(MinecraftAddress.Parse(_sakuraAddress));
            }), Action("停止隧道", async () => { _tunnelCancellation?.Cancel(); if (_sakura is not null) await _sakura.DisposeAsync(); _sakuraAddress = ""; sakuraStatus.Text = "隧道已停止"; }))));
        return PageScroll(Spaced(24, Label("联机", 34), terracotta, direct, sakura));
    }

    private static int DetectLanPort(MCHarbor.Core.Models.GameInstance game)
    {
        var path = Path.Combine(game.RunDirectory, "logs", "latest.log");
        if (!File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromHours(2)) throw new IOException("请先在游戏中对局域网开放，再读取近期日志。");
        using var stream = new FileStream(InstanceFiles.Child(game.RunDirectory, path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Seek(Math.Max(0, stream.Length - 65536), SeekOrigin.Begin); using var reader = new StreamReader(stream);
        var matches = System.Text.RegularExpressions.Regex.Matches(reader.ReadToEnd(), @"(?:Started serving on |Local game hosted on port )(\d{1,5})");
        if (matches.Count == 0 || !int.TryParse(matches[^1].Groups[1].Value, out var port) || port is < 1 or > 65535) throw new IOException("近期日志没有有效的局域网端口，请在游戏中开放局域网后重试。");
        return port;
    }

    private async Task OpenRoomAsync(string? code)
    {
        _terracotta ??= new LinuxTerracottaClient();
        await _terracotta.OpenRoomAsync(code, _model.SelectedAccount?.Name ?? HarborHost.GetPreference("username", "Player"), CancellationToken.None);
        var state = await _terracotta.GetStateAsync(CancellationToken.None); _roomCode = state.Code;
        _model.Status = state.State + " · 房间：" + state.Code + " · " + state.Address;
    }
}
