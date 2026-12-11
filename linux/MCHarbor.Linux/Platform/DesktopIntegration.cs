using System.Diagnostics;
using System.Text;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;

namespace MCHarbor.Linux.Platform;

internal static class DesktopIntegration
{
    public static Task OpenAsync(string target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); return Task.CompletedTask;
        }
        target = Path.GetFullPath(target);
        if (!File.Exists(target) && !Directory.Exists(target)) throw new FileNotFoundException("文件或目录不存在。", target);
        if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        else
        {
            var info = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            info.ArgumentList.Add(target); Process.Start(info);
        }
        return Task.CompletedTask;
    }

    public static async Task TrashAsync(string path, CancellationToken cancellation)
    {
        path = Path.GetFullPath(path);
        if (!OperatingSystem.IsLinux()) throw new IOException("移到回收站需要在 Linux 桌面中运行。");
        var tool = Executables.Find("gio") ?? throw new IOException("未找到 gio 回收站接口，请安装桌面 GIO 工具。");
        var result = await CommandRunner.RunAsync(tool, ["trash", "--", path], cancellation: cancellation);
        if (result.ExitCode != 0) throw new IOException("无法将文件移到回收站，原文件已保留。");
    }

    public static string Shortcut(GameInstance game, string targetDirectory)
    {
        if (!OperatingSystem.IsLinux()) throw new IOException("Linux 快捷方式需要在 Linux 上创建。");
        var executable = Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath ?? throw new IOException("无法定位启动器。");
        static string Quote(string text)
        {
            if (text.Any(char.IsControl)) throw new IOException("快捷方式参数不能包含控制字符。");
            return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$").Replace("%", "%%") + "\"";
        }
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(game.Directory)))[..16];
        var path = Path.Combine(targetDirectory, "mcharbor-" + id + ".desktop");
        Directory.CreateDirectory(targetDirectory);
        var name = game.Id.Replace("\n", " ").Replace("\r", " ");
        AtomicFile.Write(path, Encoding.UTF8.GetBytes($"[Desktop Entry]\nType=Application\nName=MC Harbor - {name}\nExec={Quote(executable)} --instance {Quote(game.Id)}\nIcon=mcharbor\nTerminal=false\nCategories=Game;\n"));
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
