using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MCHarbor.Core.Services;

namespace MCHarbor.Linux.Controls;

public sealed class SkinHead : Control
{
    private string _path;
    private Bitmap? _skin;
    public SkinHead(string? path = null)
    {
        _path = path ?? "";
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        AttachedToVisualTree += (_, _) => Load();
        DetachedFromVisualTree += (_, _) => { _skin?.Dispose(); _skin = null; };
    }
    public void SetSkin(string path) { _path = path; Load(); }
    private void Load()
    {
        var path = File.Exists(_path) ? _path : Path.Combine(HarborHost.ApplicationDirectory, "Assets", "Skins", "wide", "steve.png");
        Bitmap? replacement = null;
        try { replacement = new Bitmap(path); }
        catch (Exception error) when (error is IOException or ArgumentException) { }
        _skin?.Dispose(); _skin = replacement; InvalidateVisual();
    }
    public override void Render(DrawingContext context)
    {
        if (_skin is null) return;
        var scale = _skin.Size.Width / 64d; var target = new Rect(Bounds.Size);
        context.DrawImage(_skin, new Rect(8 * scale, 8 * scale, 8 * scale, 8 * scale), target);
        context.DrawImage(_skin, new Rect(40 * scale, 8 * scale, 8 * scale, 8 * scale), target);
    }
}
