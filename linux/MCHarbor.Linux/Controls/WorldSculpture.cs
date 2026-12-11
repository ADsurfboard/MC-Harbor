using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MCHarbor.Linux.Controls;

public sealed class WorldSculpture : Control
{
    public override void Render(DrawingContext context)
    {
        var scale = Matrix.CreateScale(Bounds.Width / 230, Bounds.Height / 213);
        using (context.PushTransform(scale))
        for (var i = 2; i >= 0; i--)
        {
            var y = 55 + i * 31;
            var shape = Geometry.Parse($"M20 {y + 35} L112 {y} L212 {y + 30} L120 {y + 70} Z");
            var fill = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = [new GradientStop(Color.Parse("#448EC8AC"), 0), new GradientStop(Color.Parse("#1029825B"), 1)] };
            context.DrawGeometry(fill, new Pen(new SolidColorBrush(Color.Parse("#609FD8BB")), .8), shape);
        }
    }
}
