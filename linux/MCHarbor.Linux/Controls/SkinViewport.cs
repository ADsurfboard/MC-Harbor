using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using MCHarbor.Core.Services;
using SkiaSharp;

namespace MCHarbor.Linux.Controls;

public sealed class SkinViewport : UserControl, IDisposable
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly MinecraftSkinRenderer _renderer = new(384, 384);
    private readonly WriteableBitmap _bitmap = new(new PixelSize(384, 384), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private MinecraftSkin? _skin;
    private bool _slim;
    private int _motion;
    private float _yaw = 0.35f, _pitch = -0.1f;
    private Point? _pointer;
    private double _time;
    public bool Slim { get => _slim; set { _slim = value; Draw(); } }
    public int Motion { get => _motion; set { _motion = value; UpdateTimer(); } }
    public SkinViewport()
    {
        Width = Height = 330; _image.Source = _bitmap; Content = _image;
        _timer.Tick += (_, _) => { _time += 1d / 30; if (_motion == 1) _yaw += 0.015f; Draw(); };
        AttachedToVisualTree += (_, _) => UpdateTimer(); DetachedFromVisualTree += (_, _) => _timer.Stop();
        PointerPressed += (_, e) => { _pointer = e.GetPosition(this); e.Pointer.Capture(this); };
        PointerReleased += (_, e) => { _pointer = null; e.Pointer.Capture(null); };
        PointerMoved += (_, e) =>
        {
            if (_pointer is not { } previous) return; var point = e.GetPosition(this);
            _yaw += (float)(point.X - previous.X) * 0.012f; _pitch = Math.Clamp(_pitch + (float)(point.Y - previous.Y) * 0.009f, -0.7f, 0.7f);
            _pointer = point; Draw();
        };
    }
    private void UpdateTimer()
    {
        _timer.Stop();
        if (_motion != 0 && HarborHost.GetPreference("performanceMode") != "true" && HarborHost.GetPreference("reduceMotion") != "true") _timer.Start();
        Draw();
    }
    public void SetSkin(string path, string? cape, bool slim)
    {
        if (!File.Exists(path)) path = Path.Combine(HarborHost.ApplicationDirectory, "Assets", "Skins", "wide", "steve.png");
        _skin = new MinecraftSkin(Decode(path), !string.IsNullOrWhiteSpace(cape) && File.Exists(cape) ? Decode(cape) : null); _slim = slim; Draw();
    }
    private static SkinTexture Decode(string path)
    {
        if (new FileInfo(path).Length > 4_000_000) throw new IOException("皮肤文件超过 4 MB。");
        using var source = SKBitmap.Decode(path) ?? throw new IOException("无法读取皮肤图像。");
        if (source.Width is < 16 or > 2048 || source.Height is < 16 or > 2048) throw new IOException("皮肤尺寸无效。");
        var pixels = new byte[source.Width * source.Height * 4];
        for (var y = 0; y < source.Height; y++) for (var x = 0; x < source.Width; x++)
        {
            var color = source.GetPixel(x, y); var offset = (y * source.Width + x) * 4;
            pixels[offset] = color.Blue; pixels[offset + 1] = color.Green; pixels[offset + 2] = color.Red; pixels[offset + 3] = color.Alpha;
        }
        return new SkinTexture(pixels, source.Width, source.Height);
    }
    private void Draw()
    {
        if (_skin is null) return;
        var pixels = _renderer.Draw(_skin, _slim, _yaw, _pitch, _motion == 2 ? (float)Math.Sin(_time * 3) * 0.5f : 0);
        using (var frame = _bitmap.Lock()) for (var y = 0; y < 384; y++) Marshal.Copy(pixels, y * 384 * 4, frame.Address + y * frame.RowBytes, 384 * 4);
        _image.InvalidateVisual();
    }
    public void Dispose() { _timer.Stop(); _image.Source = null; _bitmap.Dispose(); }
}
