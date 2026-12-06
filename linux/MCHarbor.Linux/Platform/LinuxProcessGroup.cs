using System.Diagnostics;

namespace MCHarbor.Linux.Platform;

internal sealed class LinuxProcessGroup(Process process) : IDisposable
{
    public static LinuxProcessGroup Start(string executable, string argument, string workingDirectory)
    {
        if (!OperatingSystem.IsLinux()) throw new IOException("联机核心需要在 Linux 上运行。");
        var info = new ProcessStartInfo("setsid") { WorkingDirectory = workingDirectory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("--wait"); info.ArgumentList.Add(executable); info.ArgumentList.Add("--hmcl"); info.ArgumentList.Add(argument);
        info.Environment["XDG_CONFIG_HOME"] = workingDirectory;
        info.Environment["XDG_DATA_HOME"] = workingDirectory;
        var owned = Process.Start(info) ?? throw new IOException("联机核心没有启动。");
        _ = owned.StandardOutput.BaseStream.CopyToAsync(Stream.Null); _ = owned.StandardError.BaseStream.CopyToAsync(Stream.Null);
        return new(owned);
    }
    public void Dispose()
    {
        try { if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(3000); } }
        finally { process.Dispose(); }
    }
}
