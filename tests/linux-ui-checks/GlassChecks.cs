using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MCHarbor.Core.Services;
using MCHarbor.Linux;
using MCHarbor.Linux.Controls;
using SkiaSharp;
using System.Text.Json;

internal static class GlassChecks
{
    internal static void Run(string fixture, string output)
    {
        var checks = new Dictionary<string, bool>();
        void Check(bool value, string title) { checks[title] = value; if (!value) throw new Exception("FAIL: " + title); Console.WriteLine("PASS: " + title); }
        var wallpaper = Path.Combine(fixture, "glass-wallpaper.png");
        using (var surface = SKSurface.Create(new SKImageInfo(1200, 800)))
        {
            using var fill = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(1200, 800), [SKColor.Parse("#87CCB6"), SKColor.Parse("#255C69"), SKColor.Parse("#8B706A")], [0, .55f, 1], SKShaderTileMode.Clamp) };
            surface.Canvas.DrawRect(0, 0, 1200, 800, fill);
            using var line = new SKPaint { Color = SKColor.Parse("#DCEBDF"), StrokeWidth = 2, IsAntialias = true, Style = SKPaintStyle.Stroke };
            for (var i = 0; i < 16; i++) surface.Canvas.DrawCircle(700, 850, 160 + i * 36, line);
            using var image = surface.Snapshot(); using var encoded = image.Encode(); using var file = File.Create(wallpaper); encoded.SaveTo(file);
        }
        HarborHost.SetPreference("wallpaperFile", wallpaper); HarborHost.SetPreference("wallpaperOpacity", "100"); HarborHost.SetPreference("glassClarity", "82");
        var window = new MainWindow(); window.Show(); Dispatcher.UIThread.RunJobs();
        Save(window, output, "glass-clear");
        var settings = window.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Tag, "设置")); Click(settings);
        var frost = window.GetVisualDescendants().OfType<CheckBox>().First(box => Equals(box.Content, "磨砂玻璃")); frost.IsChecked = true; Dispatcher.UIThread.RunJobs();
        Click(window.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Tag, "游戏"))); Save(window, output, "glass-frosted");
        Check(window.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Harbor 1.20.1"), "frosted material keeps production foreground text intact");
        Click(window.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Tag, "模组夹")));
        Click(window.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Content, "新建模组夹")));
        Check(window.FindControl<Grid>("Overlay")!.IsVisible, "glass modal opens above the production page"); Save(window, output, "glass-modal");
        window.GetVisualDescendants().OfType<TextBox>().First().Text = "玻璃验收";
        Click(window.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Content, "创建")));
        Check(!window.FindControl<Grid>("Overlay")!.IsVisible && window.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "玻璃验收"), "glass modal commits and restores its background page");
        window.Close(); Dispatcher.UIThread.RunJobs();

        // Use a high-frequency physical background to measure diffusion independently
        // of text, decorative borders, or subjective screenshot comparisons.
        var pattern = Path.Combine(fixture, "optics-pattern.png");
        using (var surface = SKSurface.Create(new SKImageInfo(1200, 800)))
        {
            using var paint = new SKPaint();
            for (var y = 0; y < 800; y += 8) for (var x = 0; x < 1200; x += 8)
            { paint.Color = (x / 8 + y / 8) % 2 == 0 ? SKColor.Parse("#72AE99") : SKColor.Parse("#193F49"); surface.Canvas.DrawRect(x, y, 8, 8, paint); }
            using var image = surface.Snapshot(); using var encoded = image.Encode(); using var file = File.Create(pattern); encoded.SaveTo(file);
        }
        HarborHost.SetPreference("frostedGlass", "false"); GlassScene.Update(new Size(1200, 800), false, pattern);
        var energy = new List<double>(); double renderMs = 0;
        foreach (var clarity in new[] { 0, 25, 50, 75, 100 })
        {
            HarborHost.SetPreference("glassClarity", clarity.ToString());
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            using var result = GlassOptics.Render(GlassScene.Current!, new Point(320, 240), new Size(320, 180), 22, Colors.Transparent);
            renderMs += System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            using var pixels = Pixels(result); energy.Add(Energy(pixels));
        }
        Check(energy.Zip(energy.Skip(1)).All(pair => pair.First < pair.Second), "clarity increases real background detail monotonically");
        Check(energy[^1] > energy[0] * 4, "frosting removes high-frequency background detail");
        HarborHost.SetPreference("frostedGlass", "true");
        using var frosted = GlassOptics.Render(GlassScene.Current!, new Point(320, 240), new Size(320, 180), 22, Colors.Transparent);
        using var frostPixels = Pixels(frosted);
        Check(Math.Abs(Energy(frostPixels) - energy[0]) < 0.01, "frosted mode remains diffuse at maximum clarity");
        HarborHost.SetPreference("frostedGlass", "false");
        using var bent = GlassOptics.Render(GlassScene.Current!, new Point(320, 240), new Size(320, 180), 22, Colors.Transparent);
        HarborHost.SetPreference("performanceMode", "true");
        using var straight = GlassOptics.Render(GlassScene.Current!, new Point(320, 240), new Size(320, 180), 22, Colors.Transparent);
        using var bentPixels = Pixels(bent); using var straightPixels = Pixels(straight);
        var edge = Difference(bentPixels, straightPixels, 3, 25); var center = Difference(bentPixels, straightPixels, 70, 110);
        Check(edge > center + 2, "refraction follows the edge while preserving the center");
        HarborHost.SetPreference("performanceMode", "false");
        var video = Path.Combine(fixture, "video-sampling.mp4"); File.WriteAllBytes(video, []);
        GlassScene.Update(new Size(1200, 800), false, video); var background = GlassScene.Background; var revision = GlassScene.Revision;
        using var frame = new SKBitmap(16, 16);
        using (var canvas = new SKCanvas(frame)) { canvas.Clear(SKColors.Red); using var paint = new SKPaint { Color = SKColors.Blue }; canvas.DrawRect(0, 8, 16, 8, paint); }
        GlassScene.SetVideoFrame(frame);
        using var firstFrame = SKBitmap.FromImage(GlassScene.Current!.Clear); var top = firstFrame.GetPixel(600, 100); var bottom = firstFrame.GetPixel(600, 700);
        Check(top.Blue > top.Red && bottom.Red > bottom.Blue, "video framebuffer samples are oriented correctly in glass");
        frame.Erase(SKColors.Lime); GlassScene.SetVideoFrame(frame);
        using var secondFrame = SKBitmap.FromImage(GlassScene.Current!.Clear);
        Check(secondFrame.GetPixel(600, 400).Green > 200 && GlassScene.Revision > revision + 1 && ReferenceEquals(background, GlassScene.Background), "dynamic video glass updates without duplicating the wallpaper layer");
        File.WriteAllText(Path.Combine(output, "..", "glass-checks-report.json"), JsonSerializer.Serialize(new { checks, detailEnergy = energy, edgeDifference = edge, centerDifference = center, fiveMaterialRendersMs = renderMs }, new JsonSerializerOptions { WriteIndented = true }));
        HarborHost.SetPreference("glassClarity", "82"); HarborHost.SetPreference("wallpaperFile", "");
    }
    private static void Click(Button button) { button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
    private static void Save(Window window, string output, string name) { using var image = window.CaptureRenderedFrame()!; image.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions()); }
    private static SKBitmap Pixels(Bitmap bitmap) { using var data = new MemoryStream(); bitmap.Save(data, new PngBitmapEncoderOptions()); data.Position = 0; return SKBitmap.Decode(data); }
    private static double Gray(SKColor color) => .2126 * color.Red + .7152 * color.Green + .0722 * color.Blue;
    private static double Energy(SKBitmap pixels)
    {
        double sum = 0; var count = 0;
        for (var y = 35; y < pixels.Height - 35; y++) for (var x = 35; x < pixels.Width - 36; x++) { sum += Math.Abs(Gray(pixels.GetPixel(x, y)) - Gray(pixels.GetPixel(x + 1, y))); count++; }
        return sum / count;
    }
    private static double Difference(SKBitmap first, SKBitmap second, int fromY, int toY)
    {
        double sum = 0; var count = 0;
        for (var y = fromY; y < toY; y++) for (var x = 40; x < first.Width - 40; x++) { sum += Math.Abs(Gray(first.GetPixel(x, y)) - Gray(second.GetPixel(x, y))); count++; }
        return sum / count;
    }
}
