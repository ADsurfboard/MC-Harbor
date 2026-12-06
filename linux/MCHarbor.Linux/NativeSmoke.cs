using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using MCHarbor.Core.Services;
using MCHarbor.Linux.Controls;
using MCHarbor.Linux.Platform;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MCHarbor.Linux;

/// <summary>Exercises the published app under X11; enabled only with an isolated test data root.</summary>
internal static class NativeSmoke
{
    internal static async Task RunAsync(Window window)
    {
        var checks = new Dictionary<string, bool>(); string? failure = null; IntPtr audio = IntPtr.Zero; var screenshotAvailable = false;
        var reportOption = Array.IndexOf(Program.Arguments, "--smoke-report");
        var report = reportOption >= 0 ? Program.Arguments[reportOption + 1] : Path.Combine(HarborHost.Paths.State, "native-smoke.json");
        void Check(bool value, string title) { checks[title] = value; Console.WriteLine($"Native check: {title} = {value}"); if (!value) throw new IOException(title); }
        try
        {
            var started = Stopwatch.StartNew();
            bool InstanceRendered() => window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Linux Native Smoke" && text.IsEffectivelyVisible && text.Bounds.Width > 0);
            while (!InstanceRendered() && started.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(50);
            Check(InstanceRendered(), "published app renders the isolated instance and bundled fonts");
            started.Restart();
            bool VideoChanges() => GlassScene.VideoFrames >= 3 && window.GetVisualDescendants().OfType<VideoViewport>().Any(view => view.DistinctBackdropFrames >= 3);
            while (!VideoChanges() && started.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(100);
            Check(VideoChanges(), "libmpv video produces changing glass backdrop frames");
            Console.WriteLine("Native check: decoding audio");
            audio = LibMpv.Create(false, "null");
            LibMpv.Command(audio, "loadfile", Path.Combine(HarborHost.ApplicationDirectory, "Assets/Voice/welcome.mp3"), "replace");
            var position = 0d; started.Restart();
            while (position < .15 && started.Elapsed < TimeSpan.FromSeconds(10))
            { await Task.Delay(100); LibMpv.mpv_get_property(audio, "time-pos", 5, out position); }
            Check(position >= .15, "bundled announcement decodes through libmpv with null audio output");
            using var child = Process.Start(new ProcessStartInfo(Path.Combine(HarborHost.ApplicationDirectory, "MCHarbor.Linux")) { UseShellExecute = false });
            if (child is null) throw new IOException("Unable to start secondary activation process.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await child.WaitForExitAsync(timeout.Token); }
            finally { if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); } }
            Check(child.ExitCode == 0, "second published process transfers activation and exits");
        }
        catch (Exception error) { failure = error.GetType().Name + ": " + error.Message; Environment.ExitCode = 1; }
        finally
        {
            if (audio != IntPtr.Zero) LibMpv.mpv_terminate_destroy(audio);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!);
            // Capture the X11 drawable without re-entering the GL control's rendering lifecycle.
            screenshotAvailable = await CaptureAsync(window, Path.ChangeExtension(report, ".png"));
            var video = window.GetVisualDescendants().OfType<VideoViewport>().Select(view => new { width = view.Bounds.Width, height = view.Bounds.Height, visible = view.IsEffectivelyVisible, softwareConversion = view.UsesSoftwareVideo, distinctFrames = view.DistinctBackdropFrames, error = view.LastPlaybackError }).ToArray();
            AtomicFile.Write(report, JsonSerializer.SerializeToUtf8Bytes(new { checks, failure, videoFrames = GlassScene.VideoFrames, video, screenshotAvailable, os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(), audioDevice = "null" }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("Native shutdown: closing window");
            window.Close();
            Console.WriteLine("Native shutdown: close requested");
        }
    }

    private static async Task<bool> CaptureAsync(Window window, string path)
    {
        if (window.TryGetPlatformHandle() is not { } native) return false;
        Process? process = null;
        try
        {
            var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true };
            foreach (var argument in new[] { "-nostdin", "-y", "-hide_banner", "-loglevel", "error", "-f", "x11grab", "-draw_mouse", "0",
                "-window_id", native.Handle.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-video_size", $"{(int)(window.Bounds.Width * window.RenderScaling)}x{(int)(window.Bounds.Height * window.RenderScaling)}",
                "-i", Environment.GetEnvironmentVariable("DISPLAY") ?? "", "-frames:v", "1", path }) start.ArgumentList.Add(argument);
            process = Process.Start(start); if (process is null) return false;
            var errors = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync(timeout.Token); await errors;
            return process.ExitCode == 0 && File.Exists(path);
        }
        catch (Exception error) { Console.WriteLine("Native screenshot unavailable: " + error.GetType().Name); return false; }
        finally
        {
            if (process is not null)
            {
                if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
                process.Dispose();
            }
        }
    }
}
