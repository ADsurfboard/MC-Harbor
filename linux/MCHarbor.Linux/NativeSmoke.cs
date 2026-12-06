using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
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
        void Check(bool value, string title) { checks[title] = value; if (!value) throw new IOException(title); }
        try
        {
            var started = Stopwatch.StartNew();
            bool InstanceRendered() => window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Linux Native Smoke" && text.IsEffectivelyVisible && text.Bounds.Width > 0);
            while (!InstanceRendered() && started.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(50);
            Check(InstanceRendered(), "published app renders the isolated instance and bundled fonts");
            started.Restart();
            while (GlassScene.VideoFrames < 3 && started.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(100);
            Check(GlassScene.VideoFrames >= 3, "libmpv OpenGL video produces changing glass backdrop frames");
            try
            {
                using var capture = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
                capture.Render(window); capture.Save(Path.ChangeExtension(report, ".png"), new PngBitmapEncoderOptions()); screenshotAvailable = true;
            }
            catch (NotSupportedException) { }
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
            if (!screenshotAvailable)
            {
                try
                {
                    using var capture = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
                    capture.Render(window); capture.Save(Path.ChangeExtension(report, ".png"), new PngBitmapEncoderOptions()); screenshotAvailable = true;
                }
                catch (Exception) { /* Diagnostics must preserve the original check failure. */ }
            }
            var video = window.GetVisualDescendants().OfType<VideoViewport>().Select(view => new { width = view.Bounds.Width, height = view.Bounds.Height, visible = view.IsEffectivelyVisible, error = view.LastPlaybackError }).ToArray();
            AtomicFile.Write(report, JsonSerializer.SerializeToUtf8Bytes(new { checks, failure, videoFrames = GlassScene.VideoFrames, video, screenshotAvailable, os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(), audioDevice = "null" }, new JsonSerializerOptions { WriteIndented = true }));
            window.Close();
        }
    }
}
