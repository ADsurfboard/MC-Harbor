using Avalonia;
using MCHarbor.Core.Services;

namespace MCHarbor.Linux;

internal static class Program
{
    internal static string[] Arguments { get; private set; } = [];
    internal static SingleInstanceHost? Instance { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        Arguments = args;
        var paths = HarborPaths.Resolve();
        paths.EnsureCreated();
        HarborHost.Configure(paths);
        if (args.Contains("--smoke-test"))
        {
            if (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(Environment.GetEnvironmentVariable("SHENGGAN_DATA_DIR") ?? ""))
                throw new IOException("Linux 冒烟检查需要显式指定隔离的 SHENGGAN_DATA_DIR。");
        }
        try
        {
            if (OperatingSystem.IsLinux())
            {
                Instance = SingleInstanceHost.Acquire();
                if (Instance is null)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    SingleInstanceHost.ForwardAsync(ParseInstance(args), timeout.Token).GetAwaiter().GetResult(); return;
                }
            }
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            if (args.Contains("--smoke-test")) Console.WriteLine("Native shutdown: desktop lifetime ended");
        }
        catch (Exception error)
        {
            File.AppendAllText(Path.Combine(paths.State, "startup.log"), $"{DateTimeOffset.UtcNow:O} {error.GetType().Name}\n{error.StackTrace}\n");
            throw;
        }
        finally
        {
            Instance?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            if (args.Contains("--smoke-test")) Console.WriteLine("Native shutdown: instance socket disposed");
        }
    }

    internal static string? ParseInstance(string[] args)
    {
        var offset = Array.IndexOf(args, "--instance");
        return offset >= 0 && offset + 1 < args.Length ? args[offset + 1] : null;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect()
        // Video needs a GL compositor on real GPUs, Debian VMs and Mesa/Xvfb.
        // Avalonia's default GLX blacklist otherwise silently disables GL controls.
        .With(new X11PlatformOptions
        {
            RenderingMode = [X11RenderingMode.Glx, X11RenderingMode.Egl, X11RenderingMode.Software],
            GlxRendererBlacklist = []
        })
        .WithInterFont().With(App.FontOptions).LogToTrace();
}
