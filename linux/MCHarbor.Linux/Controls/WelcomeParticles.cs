using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace MCHarbor.Linux.Controls;

public sealed class WelcomeParticles : Control, IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    public double Duration { get; set; } = 4.8;
    public Color Tint { get; set; } = Color.Parse("#D7F2E1");
    public WelcomeParticles() { IsHitTestVisible = false; _timer.Tick += (_, _) => InvalidateVisual(); AttachedToVisualTree += (_, _) => _timer.Start(); DetachedFromVisualTree += (_, _) => _timer.Stop(); }
    public override void Render(DrawingContext context)
    {
        var progress = Math.Clamp(_clock.Elapsed.TotalSeconds / Duration, 0, 1); var spread = Math.Min(1, progress * 2);
        for (var i = 0; i < 220; i++)
        {
            var angle = i * 2.399963; var radius = Math.Sqrt(i / 220d); var distance = radius * Math.Min(Bounds.Width, Bounds.Height) * ((1 - spread) * 0.7 + spread * 0.18);
            var x = Bounds.Width / 2 + Math.Cos(angle + progress * 0.24) * distance; var y = Bounds.Height / 2 + Math.Sin(angle) * distance * 0.62;
            var alpha = (0.15 + 0.7 * (i % 9) / 9) * (progress < 0.65 ? 1 : Math.Max(0, (1 - progress) / 0.35));
            var brush = new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), Tint.R, Tint.G, Tint.B)); context.DrawEllipse(brush, null, new Point(x, y), i % 7 == 0 ? 2 : 1, i % 7 == 0 ? 2 : 1);
        }
    }
    public void Dispose() => _timer.Stop();
}
