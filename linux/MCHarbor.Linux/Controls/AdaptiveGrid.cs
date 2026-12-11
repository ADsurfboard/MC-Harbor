using Avalonia;
using Avalonia.Controls;

namespace MCHarbor.Linux.Controls;

// Matches SwiftUI's adaptive columns and recalculates when the window is resized.
public sealed class AdaptiveGrid : Panel
{
    public double Minimum { get; init; } = 300;
    public double Maximum { get; init; } = 480;
    public double Gap { get; init; } = 14;
    private (int Columns, double Width) Columns(double available)
    {
        if (!double.IsFinite(available)) available = Minimum;
        var count = Math.Max(1, (int)((available + Gap) / (Minimum + Gap)));
        return (count, Math.Min(Maximum, Math.Max(0, (available - Gap * (count - 1)) / count)));
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        var (columns, width) = Columns(availableSize.Width);
        double height = 0, row = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(width, double.PositiveInfinity));
            row = Math.Max(row, Children[i].DesiredSize.Height);
            if (i % columns == columns - 1 || i == Children.Count - 1) { height += row + (i >= columns ? Gap : 0); row = 0; }
        }
        return new Size(columns * width + (columns - 1) * Gap, height);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, width) = Columns(finalSize.Width);
        double top = 0;
        for (var start = 0; start < Children.Count; start += columns)
        {
            var row = Children.Skip(start).Take(columns).ToArray(); var height = row.Max(child => child.DesiredSize.Height);
            for (var i = 0; i < row.Length; i++) row[i].Arrange(new Rect(i * (width + Gap), top, width, height));
            top += height + Gap;
        }
        return finalSize;
    }
}
