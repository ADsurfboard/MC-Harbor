using System.Text.Json.Nodes;
using MCHarbor.Core.Services;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private CancellationTokenSource? _translationCancellation;
    private Task? _translationTask;
    private (string Project, string[] Selected, bool Local)? _pausedTranslation;
    private (string Project, string[] Selected, bool Local)? _activeTranslation;

    private async Task TranslateProjectAsync(string project, string[] selected, bool local, CancellationToken cancellation)
    {
        if (selected.Length == 0) throw new IOException("请选择文字来源。");
        if (_translationTask is { IsCompleted: false }) throw new IOException("已有补译任务正在运行。");
        if (local && _model.Launcher.AnyRunning) throw new IOException("请先退出游戏，再进行本机补译。");
        if (local && !LocalTranslationWorker.ModelIsReady && !await DialogAsync("准备本机翻译", Secondary("首次使用会下载约 289 MB 的 OPUS-MT 英译中模型。运行库和模型保存在本机，翻译文本不上传。"), "下载并继续")) return;
        if (!local && !await DialogAsync("在线补译", Secondary("将所选来源的待翻译文本发送给设置中选择的翻译服务。账号凭据不会发送。"), "发送并翻译")) return;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        _translationCancellation = linked;
        _activeTranslation = (project, selected, local);
        _translationTask = TranslateCoreAsync(project, selected, local, linked.Token);
        try { await _translationTask; }
        finally { _translationCancellation = null; _translationTask = null; _activeTranslation = null; }
    }

    private async Task TranslateCoreAsync(string project, string[] selected, bool local, CancellationToken cancellation)
    {
        var provider = Enum.TryParse<OnlineTranslator>(HarborHost.GetPreference("translationProvider", "Bilibili"), out var value) ? value : OnlineTranslator.Bilibili;
        var online = new OnlineTranslationClient(provider, provider == OnlineTranslator.Qwen ? await _model.Secrets.ReadAsync("translation:qwen", cancellation) : null,
            HarborHost.GetPreference("qwenEndpoint"), HarborHost.GetPreference("qwenModel", "qwen-mt-plus"));
        await using var worker = local ? await LocalTranslationWorker.StartAsync(message => _model.Status = message, cancellation) : null;
        var skipped = new HashSet<string>(); var saved = 0;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            if (local && _model.Launcher.AnyRunning) { _pausedTranslation = (project, selected, true); return; }
            var pending = await _model.Launcher.InvokeAsync("langPending", new Dictionary<string, object?>
                { ["project"] = project, ["selected"] = selected, ["limit"] = 16, ["skip"] = skipped.Take(16384).ToArray() }, cancellation);
            var entries = Rows(pending, "entries"); if (entries.Length == 0) break;
            var texts = entries.Select(row => S(row, "source")).ToArray();
            var translated = local ? await worker!.TranslateAsync(texts, cancellation) : await online.TranslateAsync(texts, cancellation);
            var changes = new JsonArray();
            for (var index = 0; index < entries.Length; index++)
            {
                var row = entries[index]; var key = S(row, "resource") + "/" + S(row, "id"); skipped.Add(key);
                if (string.IsNullOrWhiteSpace(translated[index])) continue;
                changes.Add(new JsonObject { ["resource"] = S(row, "resource"), ["entry"] = S(row, "id"), ["source"] = texts[index], ["translation"] = translated[index] });
            }
            if (changes.Count > 0)
            {
                var result = await _model.Launcher.InvokeAsync("langSave", new Dictionary<string, object?>
                { ["project"] = project, ["changes"] = changes, ["onlyMissing"] = true, ["origin"] = local ? "machine" : "online" });
                saved += result["saved"]?.GetValue<int>() ?? 0;
            }
            _model.Status = $"补译已保存 {saved} 条。";
            if (skipped.Count >= 16384) break;
        }
    }

    private async Task PauseTranslationForGameAsync()
    {
        if (_translationTask is not { IsCompleted: false } task) return;
        if (_activeTranslation is { Local: true } active) _pausedTranslation = active;
        _translationCancellation?.Cancel();
        try { await task; } catch (OperationCanceledException) { }
    }
}
