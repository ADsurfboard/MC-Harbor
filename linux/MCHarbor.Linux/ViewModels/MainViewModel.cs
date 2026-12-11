using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;

namespace MCHarbor.Linux.ViewModels;

public sealed class WorkItem(string title, CancellationTokenSource cancellation) : INotifyPropertyChanged
{
    public string Title { get; } = title;
    public CancellationTokenSource Cancellation { get; } = cancellation;
    private string _detail = "处理中…";
    public string Detail { get => _detail; set { _detail = value; PropertyChanged?.Invoke(this, new(nameof(Detail))); } }
    public bool Active { get; set; } = true;
    public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    public ISecretStore Secrets { get; }
    public AccountRepository AccountStore { get; }
    public LauncherService Launcher { get; }
    public ResourceInstallQueue InstallQueue { get; }
    public ObservableCollection<GameInstance> Games { get; } = [];
    public ObservableCollection<StoredAccount> Accounts { get; } = [];
    public ObservableCollection<WorkItem> Work { get; } = [];
    private GameInstance? _selectedGame;
    public GameInstance? SelectedGame
    {
        get => _selectedGame;
        set { _selectedGame = value; if (value is not null) HarborHost.SetPreference("selectedGameDirectory", Path.GetFullPath(value.Directory)); }
    }
    public StoredAccount? SelectedAccount => Accounts.FirstOrDefault(account => account.Id == HarborHost.GetPreference("selectedAccount"));
    public bool Busy => Work.Any(item => item.Active);
    private string _status = "MC Harbor · Linux";
    public string Status { get => _status; set { _status = value; Changed(); } }
    public event Action<JsonObject>? DeviceCode;
    public event PropertyChangedEventHandler? PropertyChanged;

    public MainViewModel()
    {
        Secrets = new SecretServiceStore();
        AccountStore = new(Secrets); Launcher = new(AccountStore); InstallQueue = new(Launcher);
        Launcher.BackendEvent += message => Dispatcher.UIThread.Post(() =>
        {
            var kind = message["event"]?.GetValue<string>();
            if (kind == "progress") Status = message["message"]?.GetValue<string>() ?? Status;
            if (kind == "device") DeviceCode?.Invoke(message);
            if (kind == "launched") Status = "Minecraft 已启动，请在游戏内保存并退出。";
        });
        Launcher.RunningChanged += () => Dispatcher.UIThread.Post(() => Changed(nameof(Launcher)));
    }

    public void Refresh()
    {
        var selected = SelectedGame?.Directory ?? HarborHost.GetPreference("selectedGameDirectory");
        Games.Clear();
        foreach (var game in Launcher.Scan()) Games.Add(game);
        SelectedGame = Games.FirstOrDefault(game => game.Directory == selected) ?? Games.FirstOrDefault();
        Accounts.Clear(); foreach (var account in AccountStore.ReadAll()) Accounts.Add(account);
        Status = $"{Games.Count} 个游戏 · {Accounts.Count} 个账号"; Changed(nameof(SelectedAccount));
    }

    public async Task<bool> RunAsync(string title, Func<CancellationToken, Task> operation)
    {
        var cts = new CancellationTokenSource(); var work = new WorkItem(title, cts); Work.Insert(0, work);
        Status = title + "…"; Changed(nameof(Busy));
        try { await operation(cts.Token); work.Detail = "已完成"; return true; }
        catch (OperationCanceledException) { work.Detail = "已取消"; Status = title + "已取消。"; return false; }
        catch (Exception error)
        {
            work.Detail = "失败：" + error.Message; Status = work.Detail;
            var log = Path.Combine(HarborHost.Paths.State, "errors.log");
            try { await File.AppendAllTextAsync(log, $"{DateTimeOffset.UtcNow:O} {title}: {error.GetType().Name}\n"); } catch (IOException) { }
            return false;
        }
        finally { work.Active = false; cts.Dispose(); Changed(nameof(Busy)); work.Finished.TrySetResult(); }
    }
    public void CancelTasks() { foreach (var work in Work.Where(item => item.Active)) work.Cancellation.Cancel(); }
    public Task WaitForIdleAsync() => Task.WhenAll(Work.Where(item => item.Active).Select(item => item.Finished.Task));
    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
    public void Dispose() { CancelTasks(); Secrets.Dispose(); }
}
