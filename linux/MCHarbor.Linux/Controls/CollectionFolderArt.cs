using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MCHarbor.Linux.Controls;

public sealed class CollectionFolderArt : Control
{
    public override void Render(DrawingContext context)
    {
        using (context.PushTransform(Matrix.CreateTranslation((Bounds.Width - 210) / 2, 0)))
        {
            var edge = new Pen(new SolidColorBrush(Color.Parse("#668ACBA7")), 1);
            context.DrawGeometry(new SolidColorBrush(Color.Parse("#4029825B")), edge, Geometry.Parse("M22 42Q22 32 32 32H76L92 47H177Q187 47 187 57V135H22Z"));
            context.DrawRectangle(new SolidColorBrush(Color.Parse("#A0AAC5B6")), null, new Rect(38, 52, 130, 77), 7, 7);
            context.DrawRectangle(new SolidColorBrush(Color.Parse("#B5D0E1D5")), null, new Rect(43, 62, 137, 71), 7, 7);
            var front = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative), GradientStops = [new GradientStop(Color.Parse("#C960AD83"), 0), new GradientStop(Color.Parse("#A0327654"), 1)] };
            context.DrawGeometry(front, edge, Geometry.Parse("M22 80Q22 70 32 70H188Q198 70 196 80L186 136Q184 144 175 144H34Q25 144 24 136Z"));
        }
    }
}
